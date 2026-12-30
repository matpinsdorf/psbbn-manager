#!/usr/bin/env python3
"""Helper of ps2-nbd.sh: resumable copies and backups of the exFAT index.

Part of PSBBN Manager (GPL-3.0-or-later).

  ps2_disk.py index-save DEVICE FILE
  ps2_disk.py index-restore FILE DEVICE
  ps2_disk.py copy GAME.iso TARGET_FOLDER
  ps2_disk.py copy-ps1 GAME.cue EMBER_FOLDER
  ps2_disk.py sample FOLDER
  ps2_disk.py measure DEVICE MB
  ps2_disk.py list OPL_FOLDER
  ps2_disk.py covers OPL_FOLDER TOOLKIT FOLDER_ON_THE_PC
  ps2_disk.py clean OPL_FOLDER
  ps2_disk.py apa-save DEVICE FILE
  ps2_disk.py apa-check DEVICE [FILE [NEW_PARTITION...]]
  ps2_disk.py apa-restore FILE DEVICE
  ps2_disk.py missing OPL_FOLDER HDL_LIST TOOLKIT OUTPUT [FILE_ON_PS2...]
  ps2_disk.py lists OPL_FOLDER TOOLKIT OUTPUT_FOLDER [FILE_ON_PS2...]
  ps2_disk.py merge READY_FOLDER OPL_FOLDER
  ps2_disk.py check READY_FOLDER OPL_FOLDER

Exit codes: 0 fine, 1 error in this game, 3 connection lost, 4 already there, 75 paused.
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
SYNC_EVERY = 8 * MIB      # how much can be lost if the network drops
STEP_BACK = SYNC_EVERY    # when resuming, rewrite what had not been confirmed yet
SAMPLES = 24
MAGIC = b"PSBBN-INDEX-1\n"


def die(text, code=1):
    print(f"  [ERROR] {text}", file=sys.stderr, flush=True)
    sys.exit(code)


def event(kind, *values):
    """The app reads the "@@" lines; they do not show up in a terminal."""
    if os.environ.get("PSBBN_EVENTS"):
        print("@@", kind, *values, flush=True)


def pause_requested():
    flag = os.environ.get("PSBBN_PAUSE")
    return bool(flag) and os.path.exists(flag)


def read_at(fd, offset, length):
    parts = []
    while length:
        data = os.pread(fd, min(length, MIB), offset)
        if not data:
            raise OSError("the read ended too early")
        parts.append(data)
        offset += len(data)
        length -= len(data)
    return b"".join(parts)


# ---------------------------------------------------------------- exFAT index

class Exfat:
    """Just enough exFAT to find everything that is not file content."""

    def __init__(self, fd):
        self.fd = fd
        boot = read_at(fd, 0, 512)
        if boot[3:11] != b"EXFAT   ":
            die("The partition is not exFAT.")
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
            die(f"Invalid drive index (cluster {cluster}).")
        return self.heap + (cluster - 2) * self.cluster

    def chain(self, first, size, contiguous):
        if contiguous:
            return list(range(first, first + -(-size // self.cluster)))
        found, seen, current = [], set(), first
        while 2 <= current < self.clusters + 2:
            if current in seen:
                die("Invalid drive index (circular chain).")
            seen.add(current)
            found.append(current)
            current = struct.unpack("<I", self.fat_entry(current))[0]
        return found

    def fat_entry(self, cluster):
        data = self.fat[cluster * 4:cluster * 4 + 4]
        return data if len(data) == 4 else read_at(self.fd, self.fat_off + cluster * 4, 4)

    def regions(self):
        """(position, size) of the boot area, FAT in use, allocation bitmap and folders."""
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
            die("Allocation bitmap not found.")

        # The FAT of free clusters does not matter; keep it only up to the last one in use.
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
    partial = target + ".part"
    with open(partial, "wb") as raw, gzip.GzipFile(fileobj=raw, mode="wb", compresslevel=6) as out:
        out.write(MAGIC)
        out.write(json.dumps({"serial": volume.serial, "regions": header}).encode() + b"\n")
        for data in pieces:
            out.write(data)
    load_index(partial)       # check what was written before trusting it
    os.replace(partial, target)


def load_index(source):
    with gzip.open(source, "rb") as f:
        if f.readline() != MAGIC:
            die("This file is not an index backup.")
        header = json.loads(f.readline())
        pieces = []
        for offset, length, digest in header["regions"]:
            data = f.read(length)
            if hashlib.sha256(data).hexdigest() != digest:
                die("The index backup is damaged.")
            pieces.append((offset, data))
    return header["serial"], pieces


def restore_index(source, device):
    serial, pieces = load_index(source)
    fd = os.open(device, os.O_RDWR)
    if struct.unpack("<I", read_at(fd, 100, 4))[0] != serial:
        die("This backup belongs to another drive.")
    for offset, data in pieces:
        view = memoryview(data)
        while view:
            done = os.pwrite(fd, view[:MIB], offset)
            offset += done
            view = view[done:]
    os.fsync(fd)
    os.close(fd)


# ----------------------------------------------- PS2 partition table (APA)

def read_apa(fd):
    """Every header, following the chain from sector 0."""
    headers, position, previous = [], 0, 0
    while True:
        raw = read_at(fd, position * 512, 1024)
        words = struct.unpack("<256I", raw)
        if raw[4:8] != b"APA\0" or sum(words[1:]) & 0xFFFFFFFF != words[0]:
            die(f"The PS2 partition table is damaged at sector {position}.")
        if words[16] != position or (position and words[3] != previous):
            die(f"The PS2 partition table is out of order at sector {position}.")
        headers.append((position, raw))
        if words[2] == 0:
            break
        if words[2] <= position or len(headers) > 5000:
            die("Invalid PS2 partition table.")
        previous, position = position, words[2]
    if struct.unpack_from("<I", headers[0][1], 12)[0] != headers[-1][0]:
        die("Incomplete PS2 partition table.")
    return headers


def apa_parts(headers):
    """{(name, start): content}, without the empty spaces or the links."""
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
            die("Partitions that should not change have changed: " + ", ".join(changed))
        added = sorted(k[0] for k in now if k not in before)
        if added != sorted(new):
            die(f"Unexpected new partitions: {added}")


def restore_apa(source, device):
    headers = load_apa(source)
    fd = os.open(device, os.O_RDWR)
    if read_at(fd, 0, 1024)[16:48] != headers[0][1][16:48]:
        die("This backup belongs to another drive.")
    for start, raw in headers:
        os.pwrite(fd, raw, start * 512)
    os.fsync(fd)
    read_apa(fd)
    os.close(fd)


# ------------------------------------------------------- Game Collection

def list_games(opl):
    """[(key, type, path inside OPL, date, size)] of what is on the PS2."""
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
        if not os.environ.get("PSBBN_EVENTS"):
            print(f"  {'PS1' if kind == 'EMBER' else 'PS2':4}{size / 1e6:8.0f} MB  {name}")


def clean_partials(opl):
    """Deletes partial copies made by this program: files named ".NAME.part"."""
    folders = [os.path.join(opl, "DVD"), os.path.join(opl, "CD")]
    ember = os.path.join(opl, "Ember", "games")
    folders += [e.path for e in os.scandir(ember) if e.is_dir()] if os.path.isdir(ember) else []
    folders += [os.path.join(opl, name) for name in ("ART", "CFG", "CHT", "VMC", "nhddl")]
    count = freed = 0
    for folder in filter(os.path.isdir, folders):
        for e in list(os.scandir(folder)):
            if e.is_file() and re.fullmatch(r"\..+\.(iso|zso|bin|cue)\.part|\.psbbn\.tmp", e.name, re.I):
                freed += e.stat().st_size
                count += 1
                os.unlink(e.path)
    print(f"  [ OK ] {count} partial copies deleted ({freed // MIB} MB freed)", flush=True)


def identify(path, kind, opl, toolkit):
    """Line from the original list-builder.py (title|code|publisher|type|file|...)."""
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


def known_games(toolkit):
    try:
        with open(os.path.join(toolkit, "logs", "network-games.json"), encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {}


def remember_games(toolkit, cache):
    folder = os.path.join(toolkit, "logs")
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, "network-games.json"), "w", encoding="utf-8") as f:
        json.dump({k: v for k, v in cache.items() if v}, f, ensure_ascii=False)


def identify_all(opl, toolkit, only=()):
    """[(date, path, type, fields)] of the games on the PS2, remembering known ones."""
    cache = known_games(toolkit)
    games = [g for g in list_games(opl) if not only or g[2] in only]
    known = []
    event("stage", "Identifying the games on the PS2")
    for n, (key, kind, path, date, _) in enumerate(games, 1):
        if not cache.get(key):
            cache[key] = identify(path, kind, opl, toolkit)
        event("progress", n, len(games))
        fields = cache[key].split("|")
        if len(fields) != 7:
            print(f"  [WARNING] Could not identify {path}. It gets no artwork and stays out of the Game Collection.", flush=True)
            continue
        if kind == "EMBER":
            fields[0] = re.sub(r" +", " ", re.sub(r"\(disc .\)", "", fields[0], flags=re.I)).strip()
        known.append((date, path, kind, fields))
    remember_games(toolkit, cache)
    return known


def bring_covers(opl, toolkit, target):
    """Brings the RiptOPL cover of each game to the PC. What is already there is not read again."""
    cache = known_games(toolkit)
    folder = os.path.join(opl, "ART")
    art = {}
    for e in os.scandir(folder) if os.path.isdir(folder) else ():
        match = re.fullmatch(r"([^.].*)_COV\.(png|jpg)", e.name, re.I)
        if match:
            art[match[1]] = e

    def bring(game, read):
        """False if the cover has to be read from the PS2 and `read` is off."""
        key, kind, path, _, _ = game
        fields = cache.get(key, "").split("|")
        cover = art.get(fields[1]) if len(fields) == 7 else None
        if cover is None:
            return read or len(fields) == 7
        here, info = os.path.join(target, cover.name), cover.stat()
        if not os.path.exists(here) or os.path.getsize(here) != info.st_size or abs(os.path.getmtime(here) - info.st_mtime) > 2:
            if not read:
                return False
            with open(cover.path, "rb") as src, open(here + ".part", "wb") as dst:
                dst.write(src.read())
            os.utime(here + ".part", (info.st_mtime, info.st_mtime))
            os.replace(here + ".part", here)
        event("cover", f"{kind}|{cover.name}|{os.path.basename(path)}")
        return True

    os.makedirs(target, exist_ok=True)
    left = [g for g in list_games(opl) if not bring(g, False)]
    for n, game in enumerate(left):
        if n == 0:
            event("stage", "Loading the covers")
        if pause_requested():
            remember_games(toolkit, cache)
            sys.exit(75)
        event("progress", n, len(left))
        if not cache.get(game[0]):
            cache[game[0]] = identify(game[2], game[1], opl, toolkit)
        bring(game, True)
    remember_games(toolkit, cache)


def write_lists(opl, toolkit, folder, *only):
    """The lists that the functions of the original installer expect."""
    known = identify_all(opl, toolkit, only)
    for name, ps1 in (("ember.list", True), ("ps2.list", False)):
        with open(os.path.join(folder, name), "w", encoding="utf-8") as f:
            f.writelines("|".join(g[3]) + "\n" for g in known if (g[2] == "EMBER") == ps1)


def ready_files(ready):
    """Info first, cheats last: if it drops halfway, the next run completes it."""
    root = os.path.join(ready, "new")
    names = [os.path.relpath(os.path.join(d, f), root) for d, _, files in os.walk(root) for f in files]
    order = ("ART", "CFG", "nhddl", "VMC", "CHT")
    return root, sorted(names, key=lambda n: (order.index(n.split(os.sep)[0]), n))


def merge(ready, opl):
    root, names = ready_files(ready)
    total = sum(os.path.getsize(os.path.join(root, n)) for n in names)
    disk = os.statvfs(opl)
    if disk.f_bavail * disk.f_frsize < total + 64 * MIB:
        die(f"Not enough space on the PS2 for the game details ({total // MIB + 1} MB).")
    done = 0
    for name in names:
        target = os.path.join(opl, name)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        # One fixed name per folder: a drop leaves at most one leftover, which gets reused.
        temp = os.path.join(os.path.dirname(target), ".psbbn.tmp")
        with open(os.path.join(root, name), "rb") as src, open(temp, "wb") as dst:
            while data := src.read(MIB):
                dst.write(data)
                dst.flush()
                os.fsync(dst.fileno())
                done += len(data)
                event("progress", done, total)
        os.replace(temp, target)


def check_merge(ready, opl):
    root, names = ready_files(ready)
    for n, name in enumerate(names, 1):
        with open(os.path.join(root, name), "rb") as a, open(os.path.join(opl, name), "rb") as b:
            if a.read() != b.read():
                die(f"{name} came back different from the PS2.")
        event("progress", n, len(names))
    print(f"  [ OK ] {len(names)} files written and checked", flush=True)


def missing_games(opl, toc, toolkit, output, *wanted):
    """Writes to `output` the games on the PS2 without a shortcut in the Game Collection."""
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
        # Two discs with the same code: the newest ones are those missing.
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
    print(f"  [ OK ] {len(games)} games on the PS2, {len(lines)} without a shortcut in the Game Collection", flush=True)


# -------------------------------------------------------------- copying games

def read_direct(fd, offset, buffer):
    """Reads from the actual drive, bypassing the memory of the PC."""
    got = 0
    while got < len(buffer):
        n = os.preadv(fd, [memoryview(buffer)[got:]], offset + got)
        got += n
        if n == 0 or n % 4096:
            break
    return bytes(memoryview(buffer)[:got])


def measure(device, mib):
    """Reads the same stretch twice, uncached: different results mean that
    the network or the server corrupts data."""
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
                die("The read stopped halfway. Unstable connection.", 3)
            digest.update(block)
            event("progress", (turn * mib + n + 1) * MIB, 2 * mib * MIB)
        results.append(digest.digest())
    os.close(fd)
    if results[0] != results[1]:
        die("Two identical reads gave different results. Do not write over this network.")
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
        die(f"'{name}' does not look like a valid game image.")


class Progress:
    def __init__(self, total, start, before=0, whole=0):
        self.total, self.start = total, start
        self.before, self.whole = before, whole or total
        self.begin = self.shown = time.monotonic()
        self.tty = sys.stdout.isatty()

    def show(self, done, force=False):
        now = time.monotonic()
        quick = self.tty or os.environ.get("PSBBN_EVENTS")
        if not force and now - self.shown < (1 if quick else 15):
            return
        self.shown = now
        event("progress", self.before + done, self.whole, int((done - self.start) / max(now - self.begin, 0.001)))
        if os.environ.get("PSBBN_EVENTS") or (done == self.start and done < self.total):
            return
        speed = (done - self.start) / max(now - self.begin, 0.001)
        left = (self.total - done) / speed if speed > 0 else 0
        text = (f"         {done * 100 // max(self.total, 1):3d}%  {done // MIB} of {self.total // MIB} MB"
                f"  {speed / 1e6:.1f} MB/s  {int(left // 3600)}h{int(left % 3600 // 60):02d}min left")
        print(f"\r{text}  " if self.tty else text, end="" if self.tty else "\n", flush=True)


def exists(folder, name):
    """exFAT does not tell upper case from lower case."""
    return os.path.isdir(folder) and any(name.lower() == n.lower() for n in os.listdir(folder))


def copy(source, folder):
    name = os.path.basename(source)
    if name.startswith(".") or not name.lower().endswith((".iso", ".zso")):
        die("Only .iso and .zso (PS2) or .cue (PS1) files are accepted.")
    check_image(source)
    if exists(folder, name):
        die(f"'{name}' is already on the PS2. Nothing was changed.", 4)
    copy_file(source, folder)


def cue_tracks(cue):
    """Returns ([(file on the PC, name on the PS2)], text of the .cue for the PS2).

    PSBBN only knows .bin. Many discs come with the same image named
    .iso or .img, or with a .cue that points to the old name of the file.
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
        die("The .cue file does not say which .bin belongs to the game.")
    home, title = os.path.dirname(cue), os.path.splitext(os.path.basename(cue))[0]
    tracks, renamed = [], {}
    for name in names:
        stem, kind = os.path.splitext(name)
        if name.startswith(".") or re.search(r"[/\\]", name) or kind.lower() not in (".bin", ".iso", ".img"):
            die(f"The .cue points to '{name}'. A .bin in the same folder as the .cue is required.")
        options, target = [name], name if kind.lower() == ".bin" else stem + ".bin"
        if len(names) == 1:
            options += [title + end for end in (".bin", ".iso", ".img")]
            target = title + ".bin"
        found = next((o for o in options if os.path.isfile(os.path.join(home, o))), None)
        if found is None:
            die(f"The file '{name}', which the .cue asks for, is missing. It must be in the same folder.")
        tracks.append((os.path.join(home, found), target))
        renamed[name] = target
    if len({target.lower() for _, target in tracks}) != len(tracks):
        die("The .cue has two files with the same name.")
    return tracks, line.sub(lambda m: m[1] + renamed[m[2]] + m[3], text)


def copy_ps1(cue, games):
    """PS1 game for Ember: games/NAME/NAME.cue and its .bin files, in the same folder."""
    if not cue.lower().endswith(".cue"):
        die("For PS1, choose the .cue file.")
    tracks, text = cue_tracks(cue)
    with open(tracks[0][0], "rb") as f:
        sector = f.read(17 * 2352)
    if sector[:12] != b"\0" + b"\xff" * 10 + b"\0" or sector[16 * 2352 + 25:16 * 2352 + 30] != b"CD001":
        die(f"'{os.path.basename(tracks[0][0])}' does not look like a complete PS1 disc (2352 bytes per sector).")
    title = os.path.splitext(os.path.basename(cue))[0]
    folder = os.path.join(games, title)
    if exists(folder, os.path.basename(cue)):
        die(f"'{title}' is already on the PS2. Nothing was changed.", 4)
    os.makedirs(folder, exist_ok=True)
    whole, before = sum(os.path.getsize(track) for track, _ in tracks), 0
    for track, _ in tracks:
        if os.path.getsize(track) % 2352:
            die(f"'{os.path.basename(track)}' is incomplete. Dump the disc again.")
    for track, name in tracks:
        done = os.path.join(folder, name)
        if os.path.exists(done) and os.path.getsize(done) == os.path.getsize(track):
            print(f"         {name} was already there.", flush=True)
        else:
            copy_file(track, folder, name, before, whole)
        before += os.path.getsize(track)
    # Last: without the .cue the game does not show up yet.
    with tempfile.TemporaryDirectory() as temp:
        fixed = os.path.join(temp, title + ".cue")
        with open(fixed, "wb") as f:
            f.write(text.encode("utf-8"))
        copy_file(fixed, folder, None, whole, whole + os.path.getsize(fixed))


def copy_file(source, folder, name=None, before=0, whole=0):
    name = name or os.path.basename(source)
    total = os.path.getsize(source)
    final = os.path.join(folder, name)
    partial = os.path.join(folder, f".{name}.part")

    existing = os.path.getsize(partial) if os.path.exists(partial) else 0
    if total - existing + 64 * MIB > shutil.disk_usage(folder).free:
        die("Not enough free space on the PS2.")

    src = os.open(source, os.O_RDONLY)
    dst = os.open(partial, os.O_RDWR | os.O_CREAT, 0o644)
    direct = os.open(partial, os.O_RDONLY | os.O_DIRECT)
    buffer = mmap.mmap(-1, MIB)

    # Resume only if the piece already there really belongs to this file.
    start = max(0, (min(existing, total) - STEP_BACK) // MIB * MIB)
    if start and not (same(src, direct, 0, buffer) and same(src, direct, start - MIB, buffer)):
        start = 0
    if start:
        print(f"         Resuming where it stopped: {start // MIB} MB were already there.", flush=True)
    os.ftruncate(dst, start)

    progress = Progress(total, start, before, whole)
    done = unsynced = start
    progress.show(done, force=True)
    while done < total:
        if pause_requested():
            os.fsync(dst)
            progress.show(done, force=True)
            print(f"  [ OK ] Paused at {done // MIB} of {total // MIB} MB", flush=True)
            sys.exit(75)
        data = os.pread(src, MIB, done)
        if not data:
            die("The file on the PC changed during the copy.")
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

    # Read back from the PS2 the start, the end, the seam and random spots.
    last = max(total - 1, 0) // MIB
    points = {0, last, min(start // MIB, last), max(start // MIB - 1, 0)}
    points |= {random.randint(0, last) for _ in range(SAMPLES)}
    if os.path.getsize(partial) != total or \
            not all(same(src, direct, p * MIB, buffer) for p in sorted(points)):
        die("The check failed: what reached the PS2 differs from the file on the PC. "
            "The game was not activated.")
    for fd in (src, dst, direct):
        os.close(fd)
    os.rename(partial, final)
    parent = os.open(folder, os.O_RDONLY)
    os.fsync(parent)
    os.close(parent)
    print(f"  [ OK ] {name}: {total / MIB:.0f} MB copied, {len(points)} spots checked", flush=True)


def sample(folder):
    """Fingerprint of the list of games and of a stretch of some of them."""
    games = sorted((e.name, e.stat().st_size) for e in os.scandir(folder) if e.is_file())
    digest = hashlib.sha256(json.dumps(games).encode())
    buffer = mmap.mmap(-1, MIB)
    big = [g for g in games if g[1] >= 2 * MIB]
    for name, size in random.Random(1).sample(big, min(4, len(big))):
        fd = os.open(os.path.join(folder, name), os.O_RDONLY | os.O_DIRECT)
        digest.update(read_direct(fd, size // 2 // MIB * MIB, buffer))
        os.close(fd)
    print(digest.hexdigest())


COMMANDS = {"index-save": save_index, "index-restore": restore_index, "copy": copy, "copy-ps1": copy_ps1,
            "sample": sample, "measure": measure, "list": show_games, "clean": clean_partials,
            "covers": bring_covers,
            "apa-save": save_apa, "apa-check": check_apa, "apa-restore": restore_apa,
            "missing": missing_games, "lists": write_lists, "merge": merge, "check": check_merge}

if __name__ == "__main__":
    if len(sys.argv) < 3 or sys.argv[1] not in COMMANDS:
        print(__doc__)
        sys.exit(2)
    try:
        COMMANDS[sys.argv[1]](*sys.argv[2:])
    except KeyboardInterrupt:
        print()
        die("Interrupted. Run it again with the same game to continue where it stopped.")
    except OSError as error:
        die(f"Read or write failure ({error.strerror or error}). "
            "The connection to the PS2 may have dropped.", 3)
