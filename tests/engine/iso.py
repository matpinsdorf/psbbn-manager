# iso.py FILE CODE [ps1]: a pretend game, with the SYSTEM.CNF that identifies it.
# With ps1, writes the .bin (2352-byte sectors) and a .cue that describes it.
import os, struct, sys

target, code, ps1 = sys.argv[1], sys.argv[2], len(sys.argv) > 3
b = bytearray(os.urandom(2048 * 600))
cnf = (("BOOT = cdrom:\\%s;1\r\n" if ps1 else "BOOT2 = cdrom0:\\%s;1\r\nVER = 1.00\r\n") % code).encode()

def record(name, size, sector, kind=0):
    r = bytearray(33 + len(name) + (1 - len(name) % 2))
    r[0] = len(r)
    r[2:10] = struct.pack("<I", sector) + struct.pack(">I", sector)
    r[10:18] = struct.pack("<I", size) + struct.pack(">I", size)
    r[25] = kind; r[32] = len(name); r[33:33 + len(name)] = name
    return bytes(r)

volume = bytearray(2048)
volume[0:7] = b"\x01CD001\x01"; volume[156:190] = record(b"\0", 2048, 20, 2)
folder = record(b"\0", 2048, 20, 2) + record(b"\1", 2048, 20, 2) + record(b"SYSTEM.CNF;1", len(cnf), 21)
b[16 * 2048:17 * 2048] = volume
b[20 * 2048:21 * 2048] = folder.ljust(2048, b"\0")
b[21 * 2048:22 * 2048] = cnf.ljust(2048, b"\0")
if ps1:
    sectors = (b"\0" + b"\xff" * 10 + b"\0" + bytes(12) + b[i:i + 2048] + bytes(280) for i in range(0, len(b), 2048))
    b = b"".join(sectors)
    name = os.path.basename(target)
    with open(os.path.splitext(target)[0] + ".cue", "w", newline="") as f:
        f.write('FILE "%s" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n' % name)
open(target, "wb").write(b)
