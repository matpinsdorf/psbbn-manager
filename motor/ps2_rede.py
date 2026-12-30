#!/usr/bin/env python3
"""Apoio do ps2-nbd.sh: copia retomavel e backup do indice exFAT.

Parte do PSBBN Gerenciador (GPL-3.0-or-later).

  ps2_rede.py indice-salvar DISPOSITIVO ARQUIVO
  ps2_rede.py indice-restaurar ARQUIVO DISPOSITIVO
  ps2_rede.py copiar JOGO.iso PASTA_DESTINO
  ps2_rede.py copiar-ps1 JOGO.cue PASTA_DO_EMBER
  ps2_rede.py amostra PASTA
  ps2_rede.py medir DISPOSITIVO MB
  ps2_rede.py listar PASTA_OPL
  ps2_rede.py limpar PASTA_OPL
  ps2_rede.py apa-salvar DISPOSITIVO ARQUIVO
  ps2_rede.py apa-conferir DISPOSITIVO [ARQUIVO [NOVA_PARTICAO...]]
  ps2_rede.py apa-restaurar ARQUIVO DISPOSITIVO
  ps2_rede.py jogos PASTA_OPL LISTA_HDL TOOLKIT SAIDA [ARQUIVO_NO_PS2...]
  ps2_rede.py listas PASTA_OPL TOOLKIT PASTA_SAIDA [ARQUIVO_NO_PS2...]
  ps2_rede.py juntar PASTA_PRONTA PASTA_OPL
  ps2_rede.py conferir PASTA_PRONTA PASTA_OPL

Saidas: 0 certo, 1 erro neste jogo, 3 conexao perdida, 4 ja estava la, 75 pausado.
"""
import gzip
import hashlib
import json
import mmap
import os
import random
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import time

MIB = 1 << 20
SYNC_EVERY = 8 * MIB      # quanto pode se perder se a rede cair
STEP_BACK = SYNC_EVERY    # ao retomar, regrava o que ainda nao tinha sido confirmado
SAMPLES = 24
MAGIC = b"PSBBN-INDICE-1\n"


def die(text, code=1):
    print(f"  [ERRO] {text}", file=sys.stderr, flush=True)
    sys.exit(code)


def event(kind, *values):
    """Linhas "@@" sao lidas pela interface grafica; no terminal nao aparecem."""
    if os.environ.get("PSBBN_EVENTOS"):
        print("@@", kind, *values, flush=True)


def pause_requested():
    flag = os.environ.get("PSBBN_PAUSA")
    return bool(flag) and os.path.exists(flag)


def read_at(fd, offset, length):
    parts = []
    while length:
        data = os.pread(fd, min(length, MIB), offset)
        if not data:
            raise OSError("leitura terminou antes da hora")
        parts.append(data)
        offset += len(data)
        length -= len(data)
    return b"".join(parts)


# ---------------------------------------------------------------- indice exFAT

class Exfat:
    """O minimo de exFAT para achar tudo o que nao e conteudo de arquivo."""

    def __init__(self, fd):
        self.fd = fd
        boot = read_at(fd, 0, 512)
        if boot[3:11] != b"EXFAT   ":
            die("A particao nao e exFAT.")
        (fat_off, fat_len, heap_off, self.clusters, self.root,
         self.serial) = struct.unpack_from("<6I", boot, 80)
        self.sector = 1 << boot[108]
        self.cluster = self.sector << boot[109]
        self.fat_off = fat_off * self.sector
        self.fat_len = fat_len * self.sector
        self.heap = heap_off * self.sector
        self.fat = b""

    def position(self, cluster):
        if not 2 <= cluster < self.clusters + 2:
            die(f"Indice do disco invalido (cluster {cluster}).")
        return self.heap + (cluster - 2) * self.cluster

    def chain(self, first, size, contiguous):
        if contiguous:
            return list(range(first, first + -(-size // self.cluster)))
        found, seen, current = [], set(), first
        while 2 <= current < self.clusters + 2:
            if current in seen:
                die("Indice do disco invalido (corrente circular).")
            seen.add(current)
            found.append(current)
            current = struct.unpack("<I", self.fat_entry(current))[0]
        return found

    def fat_entry(self, cluster):
        data = self.fat[cluster * 4:cluster * 4 + 4]
        return data if len(data) == 4 else read_at(self.fd, self.fat_off + cluster * 4, 4)

    def regions(self):
        """(posicao, tamanho) do boot, FAT em uso, mapa de alocacao e pastas."""
        pending, clusters, bitmap = [self.chain(self.root, 0, False)], [], None
        while pending:
            directory = pending.pop()
            clusters += directory
            raw = b"".join(read_at(self.fd, self.position(c), self.cluster) for c in directory)
            is_dir = False
            for i in range(0, len(raw), 32):
                entry = raw[i:i + 32]
                kind = entry[0]
                if kind == 0:
                    break
                if kind in (0x81, 0x82):
                    first, size = struct.unpack_from("<IQ", entry, 20)
                    chain = self.chain(first, size, False)
                    clusters += chain
                    if kind == 0x81:
                        bitmap = (chain, size)
                elif kind == 0x85:
                    is_dir = bool(struct.unpack_from("<H", entry, 4)[0] & 0x10)
                elif kind == 0xC0 and is_dir:
                    first, size = struct.unpack_from("<IQ", entry, 20)
                    if first:
                        pending.append(self.chain(first, size, bool(entry[1] & 2)))
        if bitmap is None:
            die("Mapa de alocacao nao encontrado.")

        # A FAT de clusters livres nao importa; guarda so ate o ultimo em uso.
        bits = b"".join(read_at(self.fd, self.position(c), self.cluster) for c in bitmap[0])
        used = len(bits[:bitmap[1]].rstrip(b"\0")) * 8 + 2
        fat = min(self.fat_len, -(-used * 4 // self.sector) * self.sector)

        result = [(0, 24 * self.sector), (self.fat_off, fat)]
        for c in sorted(set(clusters)):
            start = self.position(c)
            if result[-1][0] + result[-1][1] == start and result[-1][0] >= self.heap:
                result[-1] = (result[-1][0], result[-1][1] + self.cluster)
            else:
                result.append((start, self.cluster))
        return result


def save_index(device, target):
    fd = os.open(device, os.O_RDONLY)
    volume = Exfat(fd)
    pieces, header = [], []
    for offset, length in volume.regions():
        data = read_at(fd, offset, length)
        pieces.append(data)
        header.append([offset, length, hashlib.sha256(data).hexdigest()])
    os.close(fd)
    partial = target + ".parte"
    with open(partial, "wb") as raw, gzip.GzipFile(fileobj=raw, mode="wb", compresslevel=6) as out:
        out.write(MAGIC)
        out.write(json.dumps({"serial": volume.serial, "regioes": header}).encode() + b"\n")
        for data in pieces:
            out.write(data)
    load_index(partial)       # confere o que foi gravado antes de valer
    os.replace(partial, target)


def load_index(source):
    with gzip.open(source, "rb") as f:
        if f.readline() != MAGIC:
            die("Este arquivo nao e um backup de indice.")
        header = json.loads(f.readline())
        pieces = []
        for offset, length, digest in header["regioes"]:
            data = f.read(length)
            if hashlib.sha256(data).hexdigest() != digest:
                die("O backup do indice esta danificado.")
            pieces.append((offset, data))
    return header["serial"], pieces


def restore_index(source, device):
    serial, pieces = load_index(source)
    fd = os.open(device, os.O_RDWR)
    if struct.unpack("<I", read_at(fd, 100, 4))[0] != serial:
        die("O backup e de outro disco.")
    for offset, data in pieces:
        view = memoryview(data)
        while view:
            done = os.pwrite(fd, view[:MIB], offset)
            offset += done
            view = view[done:]
    os.fsync(fd)
    os.close(fd)


# ------------------------------------------- tabela de particoes do PS2 (APA)

def read_apa(fd):
    """Todos os cabecalhos, seguindo a corrente a partir do setor 0."""
    headers, position, previous = [], 0, 0
    while True:
        raw = read_at(fd, position * 512, 1024)
        words = struct.unpack("<256I", raw)
        if raw[4:8] != b"APA\0" or sum(words[1:]) & 0xFFFFFFFF != words[0]:
            die(f"Tabela de particoes do PS2 danificada no setor {position}.")
        if words[16] != position or (position and words[3] != previous):
            die(f"Tabela de particoes do PS2 fora de ordem no setor {position}.")
        headers.append((position, raw))
        if words[2] == 0:
            break
        if words[2] <= position or len(headers) > 5000:
            die("Tabela de particoes do PS2 invalida.")
        previous, position = position, words[2]
    if struct.unpack_from("<I", headers[0][1], 12)[0] != headers[-1][0]:
        die("Tabela de particoes do PS2 incompleta.")
    return headers


def apa_parts(headers):
    """{(nome, inicio): conteudo}, sem os espacos vazios nem as ligacoes."""
    parts = {}
    for start, raw in headers:
        if struct.unpack_from("<H", raw, 72)[0]:
            parts[(raw[16:48].rstrip(b"\0").decode("latin-1"), start)] = raw[16:]
    return parts


def save_apa(device, target):
    fd = os.open(device, os.O_RDONLY)
    headers = read_apa(fd)
    os.close(fd)
    with gzip.open(target, "wt") as f:
        json.dump([[start, raw.hex()] for start, raw in headers], f)


def load_apa(source):
    with gzip.open(source, "rt") as f:
        return [(start, bytes.fromhex(raw)) for start, raw in json.load(f)]


def check_apa(device, source=None, *new):
    fd = os.open(device, os.O_RDONLY)
    now = apa_parts(read_apa(fd))
    os.close(fd)
    if source:
        before = apa_parts(load_apa(source))
        changed = [k[0] for k in before if now.get(k) != before[k]]
        if changed:
            die("Particoes que nao deviam mudar mudaram: " + ", ".join(changed))
        added = sorted(k[0] for k in now if k not in before)
        if added != sorted(new):
            die(f"Particoes novas inesperadas: {added}")


def restore_apa(source, device):
    headers = load_apa(source)
    fd = os.open(device, os.O_RDWR)
    if read_at(fd, 0, 1024)[16:48] != headers[0][1][16:48]:
        die("O backup e de outro disco.")
    for start, raw in headers:
        os.pwrite(fd, raw, start * 512)
    os.fsync(fd)
    read_apa(fd)
    os.close(fd)


# ------------------------------------------------------- Colecao de Jogos

def list_games(opl):
    """[(chave, tipo, caminho dentro da OPL, data, tamanho)] do que ha no PS2."""
    games = []
    for kind in ("CD", "DVD"):
        folder = os.path.join(opl, kind)
        for e in os.scandir(folder) if os.path.isdir(folder) else ():
            if e.is_file() and not e.name.startswith(".") and e.name.lower().endswith((".iso", ".zso")):
                info = e.stat()
                games.append((f"{kind}/{e.name}|{info.st_size}", kind, f"{kind}/{e.name}",
                              info.st_mtime, info.st_size))
    folder = os.path.join(opl, "Ember", "games")
    for e in os.scandir(folder) if os.path.isdir(folder) else ():
        if e.is_dir() and not e.name.startswith("."):
            files = [f for f in os.scandir(e.path) if not f.name.startswith(".")]
            if any(f.name.lower().endswith(".cue") for f in files):
                games.append((f"EMBER/{e.name}", "EMBER", f"Ember/games/{e.name}",
                              e.stat().st_mtime, sum(f.stat().st_size for f in files)))
    return sorted(games)


def show_games(opl):
    for _, kind, path, _, size in list_games(opl):
        name = os.path.basename(path)
        event("item", f"{kind}|{size}|{name}")
        if not os.environ.get("PSBBN_EVENTOS"):
            print(f"  {'PS1' if kind == 'EMBER' else 'PS2':4}{size / 1e6:8.0f} MB  {name}")


def clean_partials(opl):
    """Apaga copias incompletas deste programa: arquivos ".NOME.parte"."""
    folders = [os.path.join(opl, "DVD"), os.path.join(opl, "CD")]
    ember = os.path.join(opl, "Ember", "games")
    folders += [e.path for e in os.scandir(ember) if e.is_dir()] if os.path.isdir(ember) else []
    folders += [os.path.join(opl, name) for name in ("ART", "CFG", "CHT", "VMC", "nhddl")]
    count = freed = 0
    for folder in filter(os.path.isdir, folders):
        for e in list(os.scandir(folder)):
            if e.is_file() and re.fullmatch(r"\..+\.(iso|zso|bin|cue)\.parte|\.psbbn\.tmp", e.name, re.I):
                freed += e.stat().st_size
                count += 1
                os.unlink(e.path)
    print(f"  [ OK ] {count} copias incompletas apagadas ({freed // MIB} MB liberados)", flush=True)


def identify(path, kind, opl, toolkit):
    """Linha do list-builder.py original (titulo|codigo|editora|tipo|arquivo|...)."""
    with tempfile.TemporaryDirectory() as temp:
        link = os.path.join(temp, path)
        for name in ("CD", "DVD", os.path.dirname(path)):
            os.makedirs(os.path.join(temp, name), exist_ok=True)
        os.symlink(os.path.join(opl, path), link)
        output = os.path.join(temp, "ember.list" if kind == "EMBER" else "ps2.list")
        try:
            subprocess.run([os.path.join(toolkit, "scripts/venv/bin/python3"), "-u",
                            "scripts/helper/list-builder.py", temp, output],
                           cwd=toolkit, timeout=90, check=True,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            with open(output, encoding="utf-8") as f:
                return f.readline().rstrip("\n")
        except (subprocess.SubprocessError, OSError):
            return ""


def identify_all(opl, toolkit, only=()):
    """[(data, caminho, tipo, campos)] dos jogos do PS2, lembrando os ja vistos."""
    cache_file = os.path.join(toolkit, "logs", "rede-jogos.json")
    try:
        with open(cache_file, encoding="utf-8") as f:
            cache = json.load(f)
    except (OSError, ValueError):
        cache = {}

    games = [g for g in list_games(opl) if not only or g[2] in only]
    known = []
    event("etapa", "Identificando os jogos do PS2")
    for n, (key, kind, path, date, _) in enumerate(games, 1):
        if not cache.get(key):
            cache[key] = identify(path, kind, opl, toolkit)
        event("progresso", n, len(games))
        fields = cache[key].split("|")
        if len(fields) != 7:
            print(f"  [AVISO] Nao consegui identificar {path}. Fica sem artes e fora da Colecao.", flush=True)
            continue
        if kind == "EMBER":
            fields[0] = re.sub(r" +", " ", re.sub(r"\(disc .\)", "", fields[0], flags=re.I)).strip()
        known.append((date, path, kind, fields))
    os.makedirs(os.path.dirname(cache_file), exist_ok=True)
    with open(cache_file, "w", encoding="utf-8") as f:
        json.dump({k: v for k, v in cache.items() if v}, f, ensure_ascii=False)
    return known


def write_lists(opl, toolkit, folder, *only):
    """As listas que as funcoes do instalador original esperam."""
    known = identify_all(opl, toolkit, only)
    for name, ps1 in (("ember.list", True), ("ps2.list", False)):
        with open(os.path.join(folder, name), "w", encoding="utf-8") as f:
            f.writelines("|".join(g[3]) + "\n" for g in known if (g[2] == "EMBER") == ps1)


def ready_files(ready):
    """Fichas antes; o cheat por ultimo: se cair no meio, a proxima vez completa."""
    root = os.path.join(ready, "novo")
    names = [os.path.relpath(os.path.join(d, f), root) for d, _, files in os.walk(root) for f in files]
    order = ("ART", "CFG", "nhddl", "VMC", "CHT")
    return root, sorted(names, key=lambda n: (order.index(n.split(os.sep)[0]), n))


def merge(ready, opl):
    root, names = ready_files(ready)
    total = sum(os.path.getsize(os.path.join(root, n)) for n in names)
    disk = os.statvfs(opl)
    if disk.f_bavail * disk.f_frsize < total + 64 * MIB:
        die(f"Falta espaco no PS2 para os detalhes dos jogos ({total // MIB + 1} MB).")
    done = 0
    for name in names:
        target = os.path.join(opl, name)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        # Um nome fixo por pasta: uma queda deixa no maximo uma sobra, reaproveitada.
        temp = os.path.join(os.path.dirname(target), ".psbbn.tmp")
        with open(os.path.join(root, name), "rb") as src, open(temp, "wb") as dst:
            while data := src.read(MIB):
                dst.write(data)
                dst.flush()
                os.fsync(dst.fileno())
                done += len(data)
                event("progresso", done, total)
        os.replace(temp, target)


def check_merge(ready, opl):
    root, names = ready_files(ready)
    for n, name in enumerate(names, 1):
        with open(os.path.join(root, name), "rb") as a, open(os.path.join(opl, name), "rb") as b:
            if a.read() != b.read():
                die(f"{name} voltou diferente do PS2.")
        event("progresso", n, len(names))
    print(f"  [ OK ] {len(names)} arquivos gravados e conferidos", flush=True)


def missing_games(opl, toc, toolkit, output, *wanted):
    """Grava em `output` os jogos do PS2 que ainda nao tem atalho na Colecao."""
    with open(toc, encoding="utf-8", errors="replace") as f:
        labels = [line.split()[-1] for line in f if line.startswith("0x")]
    labels = [label for label in labels if label.startswith("PP.")]
    try:
        with open(os.path.join(opl, "exclude.list"), encoding="utf-8") as f:
            rows = [line.rstrip("\n").split("|") for line in f]
        hidden = {(row[1], row[4]) for row in rows if len(row) > 4}
    except OSError:
        hidden = set()

    games = identify_all(opl, toolkit)
    by_id = {}
    for game in games:
        by_id.setdefault(game[3][1], []).append(game)

    lines = []
    for code, found in by_id.items():
        prefix = "PP." + re.sub(r"_(...)\.", r"-\1", code).replace(".", "") + "."
        used = [label for label in labels if label.startswith(prefix)]
        # Dois discos com o mesmo codigo: os mais novos sao os que faltam.
        found.sort(key=lambda item: item[0], reverse=True)
        for _, path, _, fields in found[:max(len(found) - len(used), 0)]:
            if (fields[1], fields[4]) in hidden and path not in wanted:
                continue
            number = next(i for i in range(1, 100)
                          if not any(u.startswith(f"{prefix}{i:02d}") for u in used))
            tail = fields[6][len(prefix):].partition(".")[2]
            label = f"{prefix}{number:02d}.{tail}"
            used.append(label)
            lines.append("|".join([*fields[:6], label]))
    with open(output, "w", encoding="utf-8") as f:
        f.writelines(line + "\n" for line in lines)
    print(f"  [ OK ] {len(games)} jogos no PS2, {len(lines)} sem atalho na Colecao", flush=True)


# -------------------------------------------------------------- copia de jogos

def read_direct(fd, offset, buffer):
    """Le do disco de verdade, sem passar pela memoria do PC."""
    got = 0
    while got < len(buffer):
        n = os.preadv(fd, [memoryview(buffer)[got:]], offset + got)
        got += n
        if n == 0 or n % 4096:
            break
    return bytes(memoryview(buffer)[:got])


def measure(device, mib):
    """Le o mesmo trecho duas vezes, sem cache: resultados diferentes significam
    que a rede ou o servidor corrompe dados."""
    mib = int(mib)
    buffer = mmap.mmap(-1, MIB)
    fd = os.open(device, os.O_RDONLY | os.O_DIRECT)
    results = []
    start = time.monotonic()
    for turn in range(2):
        digest = hashlib.sha256()
        for n in range(mib):
            block = read_direct(fd, n * MIB, buffer)
            if len(block) != MIB:
                die("A leitura parou no meio. Conexao instavel.", 3)
            digest.update(block)
            event("progresso", (turn * mib + n + 1) * MIB, 2 * mib * MIB)
        results.append(digest.digest())
    os.close(fd)
    if results[0] != results[1]:
        die("Duas leituras iguais deram resultados diferentes. Nao use a rede para gravar.")
    print(max(int((time.monotonic() - start) * 1000 / 2), 1), file=sys.stderr)


def same(src, dst, offset, buffer):
    return read_direct(dst, offset, buffer) == os.pread(src, MIB, offset)


def check_image(path):
    name = os.path.basename(path)
    with open(path, "rb") as f:
        if name.lower().endswith(".zso"):
            good = f.read(4) == b"ZISO"
        else:
            f.seek(0x8001)
            good = f.read(5) == b"CD001"
    if not good:
        die(f"'{name}' nao parece uma imagem de jogo valida.")


class Progress:
    def __init__(self, total, start, before=0, whole=0):
        self.total, self.start = total, start
        self.before, self.whole = before, whole or total
        self.begin = self.shown = time.monotonic()
        self.tty = sys.stdout.isatty()

    def show(self, done, force=False):
        now = time.monotonic()
        quick = self.tty or os.environ.get("PSBBN_EVENTOS")
        if not force and now - self.shown < (1 if quick else 15):
            return
        self.shown = now
        event("progresso", self.before + done, self.whole, int((done - self.start) / max(now - self.begin, 0.001)))
        if os.environ.get("PSBBN_EVENTOS") or (done == self.start and done < self.total):
            return
        speed = (done - self.start) / max(now - self.begin, 0.001)
        left = (self.total - done) / speed if speed > 0 else 0
        text = (f"         {done * 100 // max(self.total, 1):3d}%  {done // MIB} de {self.total // MIB} MB"
                f"  {speed / 1e6:.1f} MB/s  faltam {int(left // 3600)}h{int(left % 3600 // 60):02d}min")
        print(f"\r{text}  " if self.tty else text, end="" if self.tty else "\n", flush=True)


def exists(folder, name):
    """O exFAT nao diferencia maiusculas de minusculas."""
    return os.path.isdir(folder) and any(name.lower() == n.lower() for n in os.listdir(folder))


def copy(source, folder):
    name = os.path.basename(source)
    if name.startswith(".") or not name.lower().endswith((".iso", ".zso")):
        die("So aceito arquivos .iso e .zso (PS2) ou .cue (PS1).")
    check_image(source)
    if exists(folder, name):
        die(f"'{name}' ja esta no PS2. Nada foi alterado.", 4)
    copy_file(source, folder)


def cue_tracks(cue):
    """Devolve ([(arquivo no PC, nome no PS2)], texto do .cue para o PS2).

    O PSBBN so reconhece .bin. Muitos discos vem com a mesma imagem chamada de
    .iso ou .img, ou com um .cue que aponta para o nome antigo do arquivo.
    """
    with open(cue, "rb") as f:
        raw = f.read(1 << 20)
    for encoding in ("utf-8-sig", "latin-1"):
        try:
            text = raw.decode(encoding)
            break
        except UnicodeDecodeError:
            continue
    line = re.compile(r'^(\s*FILE\s+")([^"]+)(")', re.M | re.I)
    names = list(dict.fromkeys(m[1] for m in line.findall(text)))
    if not names:
        die("O arquivo .cue nao diz qual e o .bin do jogo.")
    home, title = os.path.dirname(cue), os.path.splitext(os.path.basename(cue))[0]
    tracks, renamed = [], {}
    for name in names:
        stem, kind = os.path.splitext(name)
        if name.startswith(".") or re.search(r"[/\\]", name) or kind.lower() not in (".bin", ".iso", ".img"):
            die(f"O .cue aponta para '{name}'. Preciso de um .bin na mesma pasta do .cue.")
        options, target = [name], name if kind.lower() == ".bin" else stem + ".bin"
        if len(names) == 1:
            options += [title + end for end in (".bin", ".iso", ".img")]
            target = title + ".bin"
        found = next((o for o in options if os.path.isfile(os.path.join(home, o))), None)
        if found is None:
            die(f"Falta o arquivo '{name}', que o .cue pede. Ele precisa estar na mesma pasta.")
        tracks.append((os.path.join(home, found), target))
        renamed[name] = target
    if len({target.lower() for _, target in tracks}) != len(tracks):
        die("O .cue tem dois arquivos com o mesmo nome.")
    return tracks, line.sub(lambda m: m[1] + renamed[m[2]] + m[3], text)


def copy_ps1(cue, games):
    """Jogo de PS1 para o Ember: games/NOME/NOME.cue e os .bin, na mesma pasta."""
    if not cue.lower().endswith(".cue"):
        die("Para PS1, escolha o arquivo .cue.")
    tracks, text = cue_tracks(cue)
    with open(tracks[0][0], "rb") as f:
        sector = f.read(17 * 2352)
    if sector[:12] != b"\0" + b"\xff" * 10 + b"\0" or sector[16 * 2352 + 25:16 * 2352 + 30] != b"CD001":
        die(f"'{os.path.basename(tracks[0][0])}' nao parece um disco de PS1 completo (2352 bytes por setor).")
    title = os.path.splitext(os.path.basename(cue))[0]
    folder = os.path.join(games, title)
    if exists(folder, os.path.basename(cue)):
        die(f"'{title}' ja esta no PS2. Nada foi alterado.", 4)
    os.makedirs(folder, exist_ok=True)
    whole, before = sum(os.path.getsize(track) for track, _ in tracks), 0
    for track, _ in tracks:
        if os.path.getsize(track) % 2352:
            die(f"'{os.path.basename(track)}' esta incompleto. Refaca o dump.")
    for track, name in tracks:
        done = os.path.join(folder, name)
        if os.path.exists(done) and os.path.getsize(done) == os.path.getsize(track):
            print(f"         {name} ja estava la.", flush=True)
        else:
            copy_file(track, folder, name, before, whole)
        before += os.path.getsize(track)
    # Por ultimo: sem o .cue o jogo ainda nao aparece.
    with tempfile.TemporaryDirectory() as temp:
        fixed = os.path.join(temp, title + ".cue")
        with open(fixed, "wb") as f:
            f.write(text.encode("utf-8"))
        copy_file(fixed, folder, None, whole, whole + os.path.getsize(fixed))


def copy_file(source, folder, name=None, before=0, whole=0):
    name = name or os.path.basename(source)
    total = os.path.getsize(source)
    final = os.path.join(folder, name)
    partial = os.path.join(folder, f".{name}.parte")

    existing = os.path.getsize(partial) if os.path.exists(partial) else 0
    if total - existing + 64 * MIB > shutil.disk_usage(folder).free:
        die("Nao ha espaco livre suficiente no PS2.")

    src = os.open(source, os.O_RDONLY)
    dst = os.open(partial, os.O_RDWR | os.O_CREAT, 0o644)
    direct = os.open(partial, os.O_RDONLY | os.O_DIRECT)
    buffer = mmap.mmap(-1, MIB)

    # Retoma so se o pedaco que ja esta la for mesmo deste arquivo.
    start = max(0, (min(existing, total) - STEP_BACK) // MIB * MIB)
    if start and not (same(src, direct, 0, buffer) and same(src, direct, start - MIB, buffer)):
        start = 0
    if start:
        print(f"         Retomando de onde parou: {start // MIB} MB ja estavam la.", flush=True)
    os.ftruncate(dst, start)

    progress = Progress(total, start, before, whole)
    done = unsynced = start
    progress.show(done, force=True)
    while done < total:
        if pause_requested():
            os.fsync(dst)
            progress.show(done, force=True)
            print(f"  [ OK ] Pausado em {done // MIB} de {total // MIB} MB", flush=True)
            sys.exit(75)
        data = os.pread(src, MIB, done)
        if not data:
            die("O arquivo no PC mudou durante a copia.")
        view = memoryview(data)
        while view:
            n = os.pwrite(dst, view, done)
            done += n
            view = view[n:]
        if done - unsynced >= SYNC_EVERY:
            os.fsync(dst)
            unsynced = done
        progress.show(unsynced)
    os.fsync(dst)
    progress.show(done, force=True)
    if progress.tty:
        print()

    # Rele do PS2 o comeco, o fim, a emenda e pontos sorteados.
    last = max(total - 1, 0) // MIB
    points = {0, last, min(start // MIB, last), max(start // MIB - 1, 0)}
    points |= {random.randint(0, last) for _ in range(SAMPLES)}
    if os.path.getsize(partial) != total or \
            not all(same(src, direct, p * MIB, buffer) for p in sorted(points)):
        die("A conferencia falhou: o que chegou ao PS2 e diferente do arquivo do PC. "
            "O jogo nao foi ativado.")
    for fd in (src, dst, direct):
        os.close(fd)
    os.rename(partial, final)
    parent = os.open(folder, os.O_RDONLY)
    os.fsync(parent)
    os.close(parent)
    print(f"  [ OK ] {name}: {total / MIB:.0f} MB copiados, {len(points)} trechos conferidos", flush=True)


def sample(folder):
    """Impressao digital da lista de jogos e de um trecho de alguns deles."""
    games = sorted((e.name, e.stat().st_size) for e in os.scandir(folder) if e.is_file())
    digest = hashlib.sha256(json.dumps(games).encode())
    buffer = mmap.mmap(-1, MIB)
    big = [g for g in games if g[1] >= 2 * MIB]
    for name, size in random.Random(1).sample(big, min(4, len(big))):
        fd = os.open(os.path.join(folder, name), os.O_RDONLY | os.O_DIRECT)
        digest.update(read_direct(fd, size // 2 // MIB * MIB, buffer))
        os.close(fd)
    print(digest.hexdigest())


COMMANDS = {"apa-salvar": save_apa, "apa-conferir": check_apa, "apa-restaurar": restore_apa,
            "jogos": missing_games, "listar": show_games, "limpar": clean_partials,
            "listas": write_lists, "juntar": merge, "conferir": check_merge, "indice-salvar": save_index, "indice-restaurar": restore_index,
            "copiar": copy, "copiar-ps1": copy_ps1, "amostra": sample, "medir": measure}

if __name__ == "__main__":
    if len(sys.argv) < 3 or sys.argv[1] not in COMMANDS:
        print(__doc__)
        sys.exit(2)
    try:
        COMMANDS[sys.argv[1]](*sys.argv[2:])
    except KeyboardInterrupt:
        print()
        die("Interrompido. Rode de novo com o mesmo jogo para continuar de onde parou.")
    except OSError as error:
        die(f"Falha de leitura ou gravacao ({error.strerror or error}). "
            "A conexao com o PS2 pode ter caido.", 3)
