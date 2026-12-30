# iso.py ARQUIVO CODIGO [ps1]: jogo de mentira, com o SYSTEM.CNF que identifica o jogo.
# Com ps1, grava o .bin (setores de 2352 bytes) e um .cue que o descreve.
import os, struct, sys

destino, codigo, ps1 = sys.argv[1], sys.argv[2], len(sys.argv) > 3
b = bytearray(os.urandom(2048 * 600))
cnf = (("BOOT = cdrom:\\%s;1\r\n" if ps1 else "BOOT2 = cdrom0:\\%s;1\r\nVER = 1.00\r\n") % codigo).encode()

def registro(nome, tamanho, setor, tipo=0):
    r = bytearray(33 + len(nome) + (1 - len(nome) % 2))
    r[0] = len(r)
    r[2:10] = struct.pack("<I", setor) + struct.pack(">I", setor)
    r[10:18] = struct.pack("<I", tamanho) + struct.pack(">I", tamanho)
    r[25] = tipo; r[32] = len(nome); r[33:33 + len(nome)] = nome
    return bytes(r)

volume = bytearray(2048)
volume[0:7] = b"\x01CD001\x01"; volume[156:190] = registro(b"\0", 2048, 20, 2)
pasta = registro(b"\0", 2048, 20, 2) + registro(b"\1", 2048, 20, 2) + registro(b"SYSTEM.CNF;1", len(cnf), 21)
b[16 * 2048:17 * 2048] = volume
b[20 * 2048:21 * 2048] = pasta.ljust(2048, b"\0")
b[21 * 2048:22 * 2048] = cnf.ljust(2048, b"\0")
if ps1:
    setores = (b"\0" + b"\xff" * 10 + b"\0" + bytes(12) + b[i:i + 2048] + bytes(280) for i in range(0, len(b), 2048))
    b = b"".join(setores)
    nome = os.path.basename(destino)
    with open(os.path.splitext(destino)[0] + ".cue", "w", newline="") as f:
        f.write('FILE "%s" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n' % nome)
open(destino, "wb").write(b)
