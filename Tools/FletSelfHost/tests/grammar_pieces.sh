#!/usr/bin/env bash
# Grammars cut into pieces (Docs/LANG-WORKBENCH.md, from §3.6): `include` with its replaced names and words, `needs`,
# `Rule /= …`, `without`, `extends`, `layout = source`, operations. Each rule has a case that works and one that is
# refused, with its message and place (grammar_pieces/*.cases); the grammars of workbench.sh's recorded cases are read
# again through an include and must give the same text and source map.
#
#   FROG="<a frog, its arguments>" bash Tools/FletSelfHost/tests/grammar_pieces.sh [work folder]
#
# FROG runs the driver, `$CSFROG run --vm` when it is not set. PIECES_ONLY is the start of the names of the only cases to
# run.
set -euo pipefail
frog=${FROG:-${CSFROG:?set FROG to a command that runs a .flet file, or CSFROG to the C# frog} run --vm}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
rm -rf "$work/cases"
mkdir -p "$work/cases"
work=$(cd "$work" && pwd -P)
cp "$here/grammar_pieces/main.flet" "$work/src/main.flet"
cat > "$work/src/project.pad" <<PAD
project grammar_pieces {
    version     = "0.1.0"
    froglet     = "0.1"
    include std
    capabilities fs env process
    capability process "The folder a relative path starts from"
    capability env
    capability fs "/"
}
PAD
cd "$work/src"
PIECES_CASES="$here/grammar_pieces" WORKBENCH_CASES="$here/workbench" PIECES_ROOT="$root" PIECES_WORK="$work/cases" \
    $frog --entry main main.flet > "$work/report.txt" 2> "$work/errors.txt" || {
    code=$?
    cat "$work/report.txt"
    grep -A5 '^error' "$work/errors.txt" | head -60
    exit $code
}
grep -v '^[0-9]*$' "$work/report.txt"
grep -q '^[1-9][0-9]* passed, 0 failed$' "$work/report.txt"
