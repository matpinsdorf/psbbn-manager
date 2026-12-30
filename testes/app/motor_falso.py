"""Faz de conta que e o motor: mesmas linhas, sem disco nenhum. Uso: motor_falso.py ESTADO SCRIPT ARGUMENTOS..."""
import json, os, re, sys, time

sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
estado, script, args = sys.argv[1], sys.argv[2], sys.argv[3:]
def ev(*p): print("@@", *p)
def ler(nome): return open(os.path.join(estado, nome), encoding="utf-8").read().split() if os.path.exists(os.path.join(estado, nome)) else []
modo = (ler("modo") or ["certo"])[0]

if script == "ponte.py":
    tela = {"0": [["Instalador de mentira", "#4cc38a", ""]], "2": [["Copiando 40%", "", ""]]}
    print(json.dumps({"linhas": tela, "pct": 40}))
    print(json.dumps({"pergunta": {"tipo": "sn", "texto": "Continuar? (s/n)", "opcoes": ["s", "n"]}}))
    r = json.loads(sys.stdin.buffer.readline().decode("utf-8"))
    print(json.dumps({"linhas": {"3": [["Resposta: " + r["texto"].strip(), "", "#1b2030"]]}, "pct": 100}))
    sys.exit(0)

acao = args[0] if args else "preparar"
if modo == "vazio" and acao == "testar":
    print("  [ERRO] Sem conexao. No PS2, o RiptOPL precisa mostrar 'NBD Server running...'.", file=sys.stderr); sys.exit(1)
if acao in ("testar", "listar"):
    ev("etapa Conectando ao PS2"); time.sleep(0.3)
    if modo == "lento": time.sleep(3)
    ev("item DVD|4700000000|Futebol de Rua (Europe).iso"); ev("item EMBER|210000000|Labirinto (Japan)")
    ev("etapa Conferindo se a rede e confiavel")
    for n in range(1, 9): ev("progresso", n * 4000000, 32000000); time.sleep(0.05)
    print("  [ OK ] Desconectado. Nada foi gravado no PS2.")
elif acao == "fila":
    pausa = os.path.join(estado, "pausar")
    if os.name == "nt": args[2] = re.sub(r"^/mnt/(\w)/", r"\1:/", args[2])   # o app fala com o Linux; aqui e o Windows
    for n, linha in enumerate(l for l in open(args[2], encoding="utf-8").read().splitlines() if l):
        ev("jogo", n, "copiando"); ev("etapa", "Copiando", linha.split("/")[-1])
        feito = int((ler("feito") or [0])[0])
        for passo in range(feito, 21):
            ev("progresso", passo * 50000000, 1000000000, 700000); time.sleep(0.08)
            if os.path.exists(pausa):
                open(os.path.join(estado, "feito"), "w").write(str(passo)); ev("jogo", n, "pausado"); sys.exit(75)
            if modo == "cair" and passo == 8:
                print("  [ERRO] A conexao com o PS2 caiu. Rode: ps2-nbd.sh reparar IP", file=sys.stderr); ev("jogo", n, "interrompido"); sys.exit(3)
        open(os.path.join(estado, "feito"), "w").write("0"); ev("jogo", n, "pronto")
    ev("completando 1"); ev("etapa Baixando artes para o RiptOPL"); ev("progresso 1 2"); time.sleep(0.2); ev("completando 0")
elif acao == "reparar":
    open(os.path.join(estado, "modo"), "w").write("certo"); print("  [ OK ] Disco corrigido.")
