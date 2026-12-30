# hash so das partes gravadas de um arquivo esparso, ate um limite
import hashlib, os, sys
fd = os.open(sys.argv[1], os.O_RDONLY); end = int(sys.argv[2]) if len(sys.argv) > 2 else os.fstat(fd).st_size
h = hashlib.sha256(); p = 0; Z = bytes(65536)
while p < end:
    try: d0 = os.lseek(fd, p, os.SEEK_DATA)
    except OSError: break
    q = min(os.lseek(fd, d0, os.SEEK_HOLE), end); p = max(p, d0 // 65536 * 65536)
    while p < q:
        d = os.pread(fd, min(65536, end - p), p)
        if d != Z[:len(d)]: h.update(b"%d:" % p); h.update(d)
        p += len(d)
print(h.hexdigest())
