#!/usr/bin/env python3
"""Roda os scripts originais do PSBBN dentro da interface grafica.

Parte do PSBBN Gerenciador (GPL-3.0-or-later).

Os scripts originais so funcionam num terminal. Esta ponte cria um terminal de
mentira, interpreta o que aparece nele e troca mensagens JSON com a janela:

  sai:   {"linhas": {"3": [["texto", "#cor", "#fundo"], ...]}, "pct": 40,
          "pergunta": {"tipo": "sn|numero|tecla|texto|livre", ...}}
         {"fim": codigo}
  entra: {"texto": "y\\r"}   {"acao": "pausar|continuar|parar"}
         {"mouse": [botao, coluna, linha]}   (so se o programa usar o mouse)

Uso: ponte.py [--pasta PASTA] [--opcao N] [--] COMANDO...
  --pasta     pasta onde o comando roda
  --opcao N   escolhe a opcao N no menu principal e sai quando ela terminar
"""
import fcntl
import json
import os
import pty
import re
import select
import signal
import struct
import sys
import termios
import time

import pyte

COLUMNS, ROWS = 110, 45
BASIC = {"black": "#1b2030", "red": "#f26d6d", "green": "#4cc38a", "brown": "#e5b454",
         "blue": "#5b93ff", "magenta": "#c792ea", "cyan": "#5fd0e0", "white": "#dde4f0",
         "brightblack": "#6c7890", "brightred": "#ff8f8f", "brightgreen": "#7be0af",
         "brightbrown": "#ffd98a", "brightyellow": "#ffd98a", "brightblue": "#8db5ff",
         "brightmagenta": "#e0b3ff", "brightcyan": "#9be9f5", "brightwhite": "#ffffff"}


def color(value):
    if value == "default":
        return ""
    return BASIC.get(value) or ("#" + value if re.fullmatch(r"[0-9a-fA-F]{6}", value) else "")


def line_runs(screen, y):
    runs, row = [], screen.buffer[y]
    for x in range(COLUMNS):
        cell = row[x]
        fg, bg = color(cell.fg), color(cell.bg)
        if cell.reverse:
            fg, bg = bg or "#0b0f1a", fg or "#dde4f0"
        if runs and runs[-1][1:] == [fg, bg]:
            runs[-1][0] += cell.data
        else:
            runs.append([cell.data, fg, bg])
    while runs and not runs[-1][2] and not runs[-1][0].strip():
        runs.pop()
    return runs


def question(lines):
    """O que o script esta esperando, pela ultima linha escrita."""
    text = [line.strip() for line in lines if line.strip()]
    if not text:
        return None
    last = text[-1]
    yes_no = re.search(r"\((y|s|yes)/(n|no)\)\s*:?\s*$", last, re.I)
    if yes_no:
        return {"tipo": "sn", "texto": last, "opcoes": [yes_no[1].lower(), yes_no[2].lower()]}
    choices = re.search(r"\((\d(?:/\d)+)\)\s*:?\s*$", last)
    if choices:
        return {"tipo": "numero", "texto": last, "opcoes": choices[1].split("/")}
    if re.search(r"(qualquer tecla|any key|\.\.\.)\s*$", last, re.I):
        return {"tipo": "tecla", "texto": last}
    if re.search(r"[:>?]\s*$", last):
        # Um menu numerado acima da pergunta vira botoes.
        numbers = [m[1] for m in (re.match(r"^(\d|[a-z])\)\s+\S", line, re.I) for line in text) if m]
        if len(numbers) > 1:
            return {"tipo": "numero", "texto": last, "opcoes": numbers}
        return {"tipo": "texto", "texto": last}
    return {"tipo": "livre"}


def main_menu(lines):
    found = {m[1] for m in (re.match(r"^\s*([1-6q])\)\s+\S", line) for line in lines) if m}
    return found >= set("123456q")


def uses_mouse(screen):
    return (1000 << 5) in screen.mode       # o pyte guarda os modos privados assim


def session_pids(leader):
    pids = []
    for name in os.listdir("/proc"):
        if name.isdigit():
            try:
                with open(f"/proc/{name}/stat") as f:
                    fields = f.read().rpartition(")")[2].split()
            except OSError:
                continue
            if int(fields[3]) == leader:
                pids.append(int(name))
    return pids


def send(message):
    sys.stdout.write(json.dumps(message, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def main():
    args, option = sys.argv[1:], None
    if args[:1] == ["--pasta"]:
        os.chdir(args[1])
        args = args[2:]
    if args[:1] == ["--opcao"]:
        option, args = args[1], args[2:]
    if args[:1] == ["--"]:
        args = args[1:]
    if not args:
        sys.exit(__doc__)

    pid, tty = pty.fork()
    if pid == 0:
        os.environ["TERM"] = "xterm-256color"
        os.environ["COLORTERM"] = "truecolor"
        signal.signal(signal.SIGINT, signal.SIG_DFL)
        try:
            os.execvp(args[0], args)
        except OSError as error:
            print(error)
            os._exit(127)
    fcntl.ioctl(tty, termios.TIOCSWINSZ, struct.pack("HHHH", ROWS, COLUMNS, 0, 0))

    screen = pyte.Screen(COLUMNS, ROWS)
    stream = pyte.ByteStream(screen)
    sources, pending = [tty, 0], b""
    dirty, asked, menu_step, menu_left = False, False, 0, True
    last_output = last_sent = time.monotonic()
    stop_at = None

    while tty in sources:
        ready, _, _ = select.select(sources, [], [], 0.1)
        now = time.monotonic()
        if tty in ready:
            try:
                data = os.read(tty, 65536)
            except OSError:
                data = b""
            if not data:
                sources.remove(tty)
            else:
                stream.feed(data)
                dirty, asked, last_output = True, False, now
        if 0 in ready:
            data = os.read(0, 65536)
            if not data:                       # a janela fechou
                sources.remove(0)
                for p in session_pids(pid):
                    os.kill(p, signal.SIGCONT)
                os.kill(pid, signal.SIGHUP)
            pending += data
            while b"\n" in pending:
                line, pending = pending.split(b"\n", 1)
                try:
                    message = json.loads(line.decode("utf-8-sig"))
                except ValueError:
                    continue
                if "texto" in message:
                    os.write(tty, message["texto"].encode())
                if "mouse" in message and uses_mouse(screen):
                    button, x, y = message["mouse"]
                    os.write(tty, f"\x1b[<{button};{x + 1};{y + 1}M".encode())
                    if button < 64:            # 64 e 65 sao a rodinha, que nao "solta"
                        os.write(tty, f"\x1b[<{button};{x + 1};{y + 1}m".encode())
                action = message.get("acao")
                if action in ("pausar", "continuar"):
                    for p in session_pids(pid):
                        os.kill(p, signal.SIGSTOP if action == "pausar" else signal.SIGCONT)
                elif action == "parar":
                    for p in session_pids(pid):
                        os.kill(p, signal.SIGCONT)
                    os.write(tty, b"\x03")
                    stop_at = now + 8

        if stop_at and now > stop_at:          # ignorou o Ctrl+C
            stop_at = now + 8
            for p in session_pids(pid):
                os.kill(p, signal.SIGTERM)

        idle = now - last_output > 0.4
        if dirty and (now - last_sent > 0.15 or tty not in sources):
            changed = {str(y): line_runs(screen, y) for y in sorted(screen.dirty) if y < ROWS}
            screen.dirty.clear()
            percent = re.findall(r"(\d{1,3})(?:\.\d+)?%", "\n".join(screen.display))
            send({"linhas": changed, "pct": min(int(percent[-1]), 100) if percent else None})
            dirty, last_sent = False, now
        if idle and not dirty and not asked:
            asked = True
            if option and main_menu(screen.display):
                # So sai quando o menu voltar, nao enquanto a opcao ainda esta abrindo.
                if menu_left:
                    os.write(tty, (option if menu_step == 0 else "q").encode() + b"\n")
                    menu_step, menu_left = menu_step + 1, False
            else:
                menu_left = True
                send({"pergunta": {"tipo": "livre", "mouse": True} if uses_mouse(screen)
                      else question(screen.display)})

    _, status = os.waitpid(pid, 0)
    send({"fim": os.waitstatus_to_exitcode(status)})


if __name__ == "__main__":
    main()
