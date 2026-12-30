# ctrlc.py LOG COMANDO...: aperta Ctrl+C quando a marca aparece no log
import os, signal, subprocess, sys, time
p = subprocess.Popen(sys.argv[2:], start_new_session=True, preexec_fn=lambda: signal.signal(signal.SIGINT, signal.SIG_DFL))
while "falha" not in open(sys.argv[1]).read():
    if p.poll() is not None: sys.exit("terminou antes do Ctrl+C")
    time.sleep(0.1)
os.killpg(p.pid, signal.SIGINT); sys.exit(p.wait())
