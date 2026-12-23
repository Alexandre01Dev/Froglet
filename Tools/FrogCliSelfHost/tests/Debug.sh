#!/usr/bin/env bash
# Checks `frog debug`, the debugger of the frog written in Froglet (Cli/DebugSession.flet, Tools/FletVm/Debugging), by
# talking to it as an editor does (tests/dap_client.py: the Debug Adapter Protocol). It walks through
# Examples/Froglet/debugging/orders.flet and small programs written in the work folder: launch and its refusals,
# breakpoints (moved, conditional, counted, log points, in a module), step over, in and out, pause, the call stack and
# its variables, expressions and what they refuse, errors caught or not, the startup function of a project, the files,
# arguments and processes a program reaches, and the end of a session at any moment.
#
#   Tools/FrogCliSelfHost/tests/Debug.sh <native frog> <work folder>
#
# <native frog>: a frog built from this tree. <work folder>: a new or empty folder. One `ok` or `FAIL` line per check,
# then `N of M checks pass`; exit 0 when every check passes. Needs python3 (or py on Windows). Takes under a minute.
set -u
frog=${1:?usage: Debug.sh <native frog> <work folder>}
work=${2:?usage: Debug.sh <native frog> <work folder>}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Debug.sh: $work is not empty" >&2
    exit 2
fi
if command -v python3 >/dev/null 2>&1 && python3 -c "" >/dev/null 2>&1; then
    python=(python3)
elif command -v py >/dev/null 2>&1; then
    python=(py -3)
else
    echo "Debug.sh: needs python3" >&2
    exit 2
fi
exec "${python[@]}" "$here/dap_client.py" "$work" "$root" "$frog" debug
