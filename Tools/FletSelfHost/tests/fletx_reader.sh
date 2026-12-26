#!/usr/bin/env bash
# FROG="frog run" bash Tools/FletSelfHost/tests/fletx_reader.sh [work folder]
# PROOF_LIST and PROOF_INVALID contain paths under PROOF_INPUT, one per line.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
if [ "$#" = 0 ]; then trap 'rm -rf "$work"' EXIT; fi
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" >/dev/null
cp "$here"/fast_parser/Compiler{Nodes,Tokens}.flet "$here/fletx_reader/main.flet" "$work/src/"
# The reference lexer calls element() directly. The table reader must not
# get the same answer by asking it to expand a direct-call fixture again.
awk '
    { print }
    /^    fun expandScreenAt\(/ {
        hits++
        print "        if (this.source.filePath == \"direct-call.fletx\") { throw Error(\"Expansion\", \"Re-read a component at ${start}\"); }"
    }
    END { if (hits != 1) { print "expected one expandScreenAt in Lexer.flet" > "/dev/stderr"; exit 1 } }
' "$root/Tools/FletSelfHost/Lexing/Lexer.flet" > "$work/src/Lexing/Lexer.flet"
cat > "$work/src/project.pad" <<'PAD'
project fletx_reader {
    include std
    capability env
    capability fs "/"
    capability process "Resolve relative paths"
}
PAD
export PROOF_INPUT=${PROOF_INPUT:-$root}
cd "$work/src"
${FROG:-frog run} --entry main main.flet | tee ../results.txt
grep -q '^fletx_reader: ok' ../results.txt
