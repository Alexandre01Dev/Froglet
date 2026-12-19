#!/usr/bin/env bash
# Checks that the memory of a long-running `frog lsp` levels off, as an editor keeps it open for hours: one server,
# Examples/Froglet/include_html/main.flet and Tools/FletSelfHost/Lexing/Lexer.flet open, then <edits> whole-text
# edits of main.flet alternating a valid text and one with an error (so its diagnostics change each time), each
# followed by a hover and a definition; every 10 edits include_html/wrong.flet is opened and closed, every 25 the
# Lexer is edited and its semantic tokens asked for. The resident and private memory are sampled every 10 edits.
#
# Passes when, the first third being the warm-up, the last third's peak is at most 5% above the middle third's, for
# both; prints the series, the start, peak and end, and the growth per edit after the warm-up.
#
#   Tools/FrogCliSelfHost/tests/LspMemory.sh <native frog> <work folder> [<edits>, 300 by default]
#
# Slow (several minutes): not part of Lsp.sh. Needs python3 (or py on Windows).
set -u
frog=${1:?usage: LspMemory.sh <native frog> <work folder> [edits]}
work=${2:?usage: LspMemory.sh <native frog> <work folder> [edits]}
edits=${3:-300}
root=$(cd "$(dirname "$0")/../../.." && pwd)
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "LspMemory.sh: $work is not empty" >&2
    exit 2
fi
if command -v python3 >/dev/null 2>&1 && python3 -c "" >/dev/null 2>&1; then
    python=(python3)
elif command -v py >/dev/null 2>&1; then
    python=(py -3)
else
    echo "LspMemory.sh: needs python3" >&2
    exit 2
fi
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*)
        mkdir -p "$work/bin"
        cp "$frog" "$work/bin/frog.exe"
        frog=$(cygpath -w "$work/bin/frog.exe")
        root=$(cygpath -w "$root")
        work=$(cygpath -w "$work")
        here=$(cygpath -w "$here")
        ;;
esac
export FROG_REPO_ROOT="$root"
"${python[@]}" "$here/lsp_client.py" memory "$frog" "$root" "$work" "$edits"
