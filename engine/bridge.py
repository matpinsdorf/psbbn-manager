#!/usr/bin/env python3
"""Runs the original PSBBN scripts inside the app.

Part of PSBBN Manager (GPL-3.0-or-later).

The original scripts only work in a terminal. This bridge creates a pretend
terminal, interprets what shows up in it and trades JSON messages with the window:

  out: {"lines": {"3": [["text", "#color", "#background"], ...]}, "pct": 40}
       {"question": {"type": "yesno|number|key|text|free", ...}}
       {"end": code}
  in:  {"text": "y\\r"}   {"action": "pause|resume|stop"}
       {"mouse": [button, column, line]}   (only if the program uses the mouse)

Usage: bridge.py [--dir FOLDER] [--option N] [--] COMMAND...
  --dir       folder where the command runs
  --option N  picks option N in the main menu and leaves once it is done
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
    """What the script is waiting for, going by the last line written."""
    text = [line.strip() for line in lines if line.strip()]
    if not text:
        return None
    last = text[-1]
    yes_no = re.search(r"\((y|s|yes)/(n|no)\)\s*:?\s*$", last, re.I)
    if yes_no:
        return {"type": "yesno", "text": last, "options": [yes_no[1].lower(), yes_no[2].lower()]}
    choices = re.search(r"\((\d(?:/\d)+)\)\s*:?\s*$", last)
    if choices:
        return {"type": "number", "text": last, "options": choices[1].split("/")}
    if re.search(r"(qualquer tecla|any key|\.\.\.)\s*$", last, re.I):
        return {"type": "key", "text": last}
    if re.search(r"[:>?]\s*$", last):
        # A numbered menu above the question becomes buttons.
        numbers = [m[1] for m in (re.match(r"^(\d|[a-z])\)\s+\S", line, re.I) for line in text) if m]
        if len(numbers) > 1:
            return {"type": "number", "text": last, "options": numbers}
        return {"type": "text", "text": last}
    return {"type": "free"}


def main_menu(lines):
    found = {m[1] for m in (re.match(r"^\s*([1-6q])\)\s+\S", line) for line in lines) if m}
    return found >= set("123456q")


def uses_mouse(screen):
    return (1000 << 5) in screen.mode       # pyte keeps the private modes like this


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
    if args[:1] == ["--dir"]:
        os.chdir(args[1])
        args = args[2:]
    if args[:1] == ["--option"]:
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
            if not data:                       # the window closed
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
                if "text" in message:
                    os.write(tty, message["text"].encode())
                if "mouse" in message and uses_mouse(screen):
                    button, x, y = message["mouse"]
                    os.write(tty, f"\x1b[<{button};{x + 1};{y + 1}M".encode())
                    if button < 64:            # 64 and 65 are the wheel, which is never "released"
                        os.write(tty, f"\x1b[<{button};{x + 1};{y + 1}m".encode())
                action = message.get("action")
                if action in ("pause", "resume"):
                    for p in session_pids(pid):
                        os.kill(p, signal.SIGSTOP if action == "pause" else signal.SIGCONT)
                elif action == "stop":
                    for p in session_pids(pid):
                        os.kill(p, signal.SIGCONT)
                    os.write(tty, b"\x03")
                    stop_at = now + 8

        if stop_at and now > stop_at:          # ignored Ctrl+C
            stop_at = now + 8
            for p in session_pids(pid):
                os.kill(p, signal.SIGTERM)

        idle = now - last_output > 0.4
        if dirty and (now - last_sent > 0.15 or tty not in sources):
            changed = {str(y): line_runs(screen, y) for y in sorted(screen.dirty) if y < ROWS}
            screen.dirty.clear()
            percent = re.findall(r"(\d{1,3})(?:\.\d+)?%", "\n".join(screen.display))
            send({"lines": changed, "pct": min(int(percent[-1]), 100) if percent else None})
            dirty, last_sent = False, now
        if idle and not dirty and not asked:
            asked = True
            if option and main_menu(screen.display):
                # Leave only when the menu comes back, not while the option is still opening.
                if menu_left:
                    os.write(tty, (option if menu_step == 0 else "q").encode() + b"\n")
                    menu_step, menu_left = menu_step + 1, False
            else:
                menu_left = True
                send({"question": {"type": "free", "mouse": True} if uses_mouse(screen)
                      else question(screen.display)})

    _, status = os.waitpid(pid, 0)
    send({"end": os.waitstatus_to_exitcode(status)})


if __name__ == "__main__":
    main()
