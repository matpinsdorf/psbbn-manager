# Rede de mentira: porta_local porta_servidor KB_por_s [bytes_ate_falhar] [cair|travar]
import socket, sys, threading, time, os
lp, sp, rate = int(sys.argv[1]), int(sys.argv[2]), int(sys.argv[3]) * 1024
limit = int(sys.argv[4]) if len(sys.argv) > 4 else 0; how = sys.argv[5] if len(sys.argv) > 5 else ""
sent = [0]; dead = threading.Event()
def pump(a, b, up):
    while True:
        d = a.recv(4096)
        if not d: break
        if dead.is_set(): time.sleep(3600)
        time.sleep(len(d) / rate)
        b.sendall(d)
        if up != (how == "cairler"):
            sent[0] += len(d)
            if limit and sent[0] >= limit:
                print("falha provocada", flush=True)
                if how in ("cair", "cairler"): os._exit(0)
                if how == "avisar": sent[0] = -10**12
                else: dead.set()
    for s in (a, b):
        try: s.shutdown(2)
        except OSError: pass
l = socket.socket(); l.setsockopt(1, 2, 1); l.bind(("127.0.0.1", lp)); l.listen(4)
while True:
    c, _ = l.accept(); s = socket.create_connection(("127.0.0.1", sp))
    for k in (c, s): k.setsockopt(6, 1, 1)
    c.setsockopt(1, 8, 65536)
    threading.Thread(target=pump, args=(c, s, True), daemon=True).start()
    threading.Thread(target=pump, args=(s, c, False), daemon=True).start()
