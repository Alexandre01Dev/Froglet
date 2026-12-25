#!/usr/bin/env bash
# Checks `frog lsp`, the Language Server Protocol server of the frog written in Froglet (Cli/Lsp.flet), by talking to
# it as an editor does (tests/lsp_client.py: Content-Length framing, JSON-RPC):
#
# - the lifecycle (initialize and its capabilities, initialized and the workspace/configuration request, shutdown,
#   exit, a request before initialize, an unknown method);
# - the diagnostics of `frog check --no-fix`: none on Examples/Froglet/include_html/main.flet and
#   include_css/good.fletx, FLET1771 at `page.mroe` in include_html/wrong.flet, FLET1343-1345 at their places in
#   include_css/wrong.fletx; incremental and whole-text edits; an included page open and unsaved in the editor;
#   didClose; the time from an edit to its diagnostics;
# - hover, definition, typeDefinition, references, documentSymbol, foldingRange, semanticTokens/full, completion
#   (names, members after a dot), signatureHelp, prepareRename and rename (and the names it refuses), codeAction
#   (frog fix's certain repair, an import of a name another file exports);
# - names of other files, Froglet's, C's and Rust's: hover, signatures, places, completion, rename, their errors; what an
#   edit, a save, a file made or removed does to the programs that name it; the same answers for each language that the
#   frog calls; every name of a program renamed in turn, the program compiled each time; the time a header of 10,000 lines
#   takes; that no process is started;
# - languages with a grammar: a project with two of its own, a program that includes a file of each, and a wrong grammar:
#   every answer in their files and across them, their errors, a rename compiled again; the .fgram files themselves; what
#   saving one does to the files of its language;
# - a .ts beside a .flet: completion, hover, definition, a mistake in the .ts shown there;
# - froglet/introspect/document, froglet/introspect/analysis, froglet/contractAccess;
# - messages over 16 KiB both ways (a large file opened, its semantic tokens), positions in UTF-16 after an emoji,
#   and that no file is written.
#
#   Tools/FrogCliSelfHost/tests/Lsp.sh <native frog> <work folder>
#
# <native frog>: a frog built from this tree (its std.cli has readText and writeText). <work folder>: a new or empty
# folder. One `ok` or `FAIL` line per check, then `N of M checks pass`; exit 0 when every check passes. Needs python3
# (or py on Windows). Takes about a minute. LspMemory.sh is the slow check that the memory levels off.
set -u
frog=${1:?usage: Lsp.sh <native frog> <work folder>}
work=${2:?usage: Lsp.sh <native frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Lsp.sh: $work is not empty" >&2
    exit 2
fi
if command -v python3 >/dev/null 2>&1 && python3 -c "" >/dev/null 2>&1; then
    python=(python3)
elif command -v py >/dev/null 2>&1; then
    python=(py -3)
else
    echo "Lsp.sh: needs python3" >&2
    exit 2
fi
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*)
        # Windows starts a program only by a name ending in .exe.
        mkdir -p "$work/bin"
        cp "$frog" "$work/bin/frog.exe"
        frog=$(cygpath -w "$work/bin/frog.exe")
        root=$(cygpath -w "$root")
        work=$(cygpath -w "$work")
        here=$(cygpath -w "$here")
        ;;
esac
export FROG_REPO_ROOT="$root"
"${python[@]}" "$here/lsp_client.py" checks "$frog" "$root" "$work"
