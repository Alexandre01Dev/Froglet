#!/usr/bin/env bash
# `frog run` and the program it built stop as one: told to stop by another program (SIGTERM, SIGINT) or by a terminal's
# Ctrl+C, frog ends of that signal and leaves no program behind (froglet_os_pass_on, fletllvm-process.h). The C# frog
# runs the program in its own process. Needs python3, which has pseudo-terminals.
#
#   Tools/FrogCliSelfHost/tests/RunStops.sh <frog> <work folder>
set -u
frog=${1:?usage: RunStops.sh <frog> <work folder>}
work=${2:?usage: RunStops.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd -P)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
printf 'async fun main() {\n    print("up");\n    await sleep(600s);\n}\nmain().detach();\n' > "$work/server.flet"
cat > "$work/stops.py" <<'PY'
import os, pty, select, signal, subprocess, sys, time

frog, program = sys.argv[1:3]


def below(top):
    rows = [l.split(None, 2) for l in subprocess.run(["ps", "-axo", "pid=,ppid="], capture_output=True, text=True).stdout.splitlines()]
    found, more = [], [top]
    while more:
        more = [int(p) for p, parent in rows if int(parent) in more]
        found += more
    return found


def alive(pid):
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False


failed = 0
for how, told in (("SIGTERM", signal.SIGTERM), ("SIGINT", signal.SIGINT), ("Ctrl+C", signal.SIGINT)):
    pid, screen = pty.fork()
    if pid == 0:
        signal.signal(signal.SIGINT, signal.SIG_DFL)  # a shell starts what it puts in the background with it ignored
        os.execv(frog, [frog, "run", program])
    said, ended, limit = b"", 0, time.time() + 900

    def listen():
        global said
        if select.select([screen], [], [], 0.1)[0]:
            try:
                said += os.read(screen, 4000)
            except OSError:
                time.sleep(0.1)

    while b"up" not in said and time.time() < limit:
        listen()
    started = below(pid)
    if how == "Ctrl+C":
        os.write(screen, b"\x03")
    else:
        os.kill(pid, told)
    limit = time.time() + 60
    while not ended and time.time() < limit:
        listen()
        ended, status = os.waitpid(pid, os.WNOHANG)
    left = [p for p in started if alive(p)]
    good = ended and os.WIFSIGNALED(status) and os.WTERMSIG(status) == told and started and not left
    print(("ok   " if good else "FAIL ") + how + ("" if good else f": ended {ended}, status {status}, started {started}, left {left}, said {said[-300:]}"))
    failed += not good
    for p in left + ([] if ended else [pid]):
        os.kill(p, signal.SIGKILL)
sys.exit(1 if failed else 0)
PY
python3 -I "$work/stops.py" "$frog" "$work/server.flet"
