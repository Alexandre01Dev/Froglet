#!/usr/bin/env bash
# Compare the fast lexer and flat tree with the workbench, including the cases where it must take over.
# Also compare compiler tokens against Lexer.flet. Optionally set PROOF_LIST to a list of paths under PROOF_INPUT.
# PROOF_NODES requires complete compiler trees for every listed path. PROOF_INVALID requires deferral
# to the existing diagnostics for every listed invalid file. Both lists contain paths under PROOF_INPUT.
#   FROG="<command that runs a .flet file>" bash Tools/FletSelfHost/tests/fast_parser.sh [work folder]
set -euo pipefail
frog=${FROG:-${CSFROG:?set FROG to a command that runs a .flet file, or CSFROG to the C# frog} run --vm}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
if [ "$#" = 0 ]; then trap 'rm -rf "$work"' EXIT; fi
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
work=$(cd "$work" && pwd -P)
cp "$here"/fast_parser/*.flet "$work/src/"
cat > "$work/src/project.pad" <<PAD
project fast_parser {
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
export FAST_TESTS="$here" FAST_GRAMMAR="$here/../Bundled/froglet.grammar"
ulimit -t 100 2> /dev/null || true
$frog --entry main main.flet | tee "$work/result.txt"
grep -q '^fast_parser: ok ' "$work/result.txt"
