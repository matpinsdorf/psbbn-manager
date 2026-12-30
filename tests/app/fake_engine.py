"""Pretends to be the engine: the same lines, without any drive. Usage: fake_engine.py STATE SCRIPT ARGUMENTS..."""
import json, os, re, struct, sys, time, zlib

sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
state, script, args = sys.argv[1], sys.argv[2], sys.argv[3:]
def ev(*p): print("@@", *p)
def read(name): return open(os.path.join(state, name), encoding="utf-8").read().split() if os.path.exists(os.path.join(state, name)) else []
mode = (read("mode") or ["fine"])[0]

if script == "bridge.py":
    screen = {"0": [["Pretend installer", "#4cc38a", ""]], "2": [["Copying 40%", "", ""]]}
    print(json.dumps({"lines": screen, "pct": 40}))
    print(json.dumps({"question": {"type": "yesno", "text": "Continue? (y/n)", "options": ["y", "n"]}}))
    r = json.loads(sys.stdin.buffer.readline().decode("utf-8"))
    print(json.dumps({"lines": {"3": [["Answer: " + r["text"].strip(), "", "#1b2030"]]}, "pct": 100}))
    sys.exit(0)

action = args[0] if args else "prepare"
if mode == "no-server" and action == "test":
    print("  [ERROR] No connection. RiptOPL on the PS2 must be showing 'NBD Server running...'.", file=sys.stderr); sys.exit(1)
if action in ("test", "list"):
    if action == "list" and mode == "no-list": print("  [ERROR] Could not open the games partition.", file=sys.stderr); sys.exit(1)
    ev("stage Connecting to the PS2"); time.sleep(0.3)
    if mode == "slow": time.sleep(3)
    ev("item DVD|4700000000|Street Football (Europe).iso"); ev("item EMBER|210000000|Maze (Japan)")
    if action == "list":
        ev("stage Loading the covers"); os.makedirs(os.path.join(state, "covers"), exist_ok=True)
        for n, (game, color) in enumerate((("DVD|SLES_000.01_COV.png|Street Football (Europe).iso", b"\x20\x90\x50"), ("EMBER|SLPS_000.02_COV.png|Maze (Japan)", b"\xc0\x50\x30"))):
            ev("progress", n, 2); time.sleep(1.5 if mode == "slow-covers" else 0.1)
            if os.path.exists(os.path.join(state, "pause")): print("  [ OK ] Disconnected."); sys.exit(75)
            chunk = lambda kind, data: struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
            with open(os.path.join(state, "covers", game.split("|")[1]), "wb") as f:
                f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 140, 200, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress((b"\0" + color * 140) * 200)) + chunk(b"IEND", b""))
            ev("cover", game)
        print("  [ OK ] Disconnected."); sys.exit(0)
    ev("stage Checking if the network is reliable")
    for n in range(1, 9): ev("progress", n * 4000000, 32000000); time.sleep(0.05)
    print("  [ OK ] Reliable reads: 32 MB read twice, identical"); print("  [ OK ] Disconnected. Nothing was written to the PS2.")
elif action == "queue":
    pause = os.path.join(state, "pause")
    if os.name == "nt": args[2] = re.sub(r"^/mnt/(\w)/", r"\1:/", args[2])   # the app talks to Linux; here it is Windows
    for n, line in enumerate(l for l in open(args[2], encoding="utf-8").read().splitlines() if l):
        ev("game", n, "copying"); ev("stage", "Copying", line.split("/")[-1])
        for step in range(int((read("done") or [0])[0]), 21):
            ev("progress", step * 50000000, 1000000000, 700000); time.sleep(0.08)
            if os.path.exists(pause):
                open(os.path.join(state, "done"), "w").write(str(step)); ev("game", n, "paused"); sys.exit(75)
            if mode == "drop" and step >= 8:
                print("  [ERROR] Read or write failure (Input/output error). The connection to the PS2 may have dropped. Run: ps2-nbd.sh repair IP", file=sys.stderr)
                ev("game", n, "interrupted"); sys.exit(3)
        open(os.path.join(state, "done"), "w").write("0"); ev("game", n, "done")
    ev("completing 1"); ev("stage Downloading artwork for RiptOPL"); ev("progress 1 2"); time.sleep(0.2); ev("completing 0")
elif action == "repair":
    open(os.path.join(state, "mode"), "w").write("fine"); print("  [ OK ] Drive repaired.")
