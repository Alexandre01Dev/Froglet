#!/usr/bin/env bash
# The grammar of .fletx files (Bundled/froglet.grammar/fletx.fgram) reads what Lexer.flet and Parser.flet read, with the same
# decisions: each element, component, attribute, text, hole, state, effect and store has the same place for both, and the Froglet
# around them and inside them is the same tree (froglet_grammar.sh compares that one alone).
# The lexer writes markup as other tokens, so the driver runs copies of it and of the parser that note what they read:
# fletx_grammar/notes.awk makes them from the sources at each run, and stops when a line that it looks for has changed.
#   fletx_grammar/accepted.cases  texts of every form, that must read alike; every rule of these pieces must serve in one
#   fletx_grammar/refused.cases   texts that both must refuse
#   fletx_grammar/known.cases     the differences there are, each with its reason
#   fletx_grammar/markup.cases    checks requested by the Fletx host on clean trees, separate from the raw reader
#   fletx_grammar/languages/      a small language with other words that takes the pieces of markup and state
#   and about 60 files of the repository, their text given back to the character
# A form that changes in Lexer.flet changes in its piece, and gets a case here.
#
#   FROG="<a frog, its arguments>" bash Tools/FletSelfHost/tests/fletx_grammar.sh [work folder]
#
# FROG runs the driver, `$CSFROG run --vm` when it is not set. GRAMMAR_FOLDER is another folder of pieces to try.
# PROOF_FAST=1 also compares the compiled grammar. PROOF_LIST may point to a list of files under PROOF_INPUT.
# PROOF_MARKUP=1 applies the host's markup checks to that list.
set -euo pipefail
frog=${FROG:-${CSFROG:?set FROG to a command that runs a .flet file, or CSFROG to the C# frog} run --vm}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
work=$(cd "$work" && pwd -P)
cp "$here"/fletx_grammar/*.flet "$here/fast_parser/Same.flet" "$work/src/"
noted() { awk -f "$here/fletx_grammar/notes.awk" "$1" > "$work/noted" && mv "$work/noted" "$2"; }
for file in Lexing/Lexer.flet Parsing/Parser.flet Syntax/SyntaxToken.flet; do noted "$root/Tools/FletSelfHost/$file" "$work/src/$file"; done
noted "$here/froglet_grammar/Kinds.flet" "$work/src/Kinds.flet"
cat "$here/froglet_grammar/kinds.txt" "$here/fletx_grammar/kinds.txt" > "$work/kinds.txt"
cat > "$work/src/project.pad" <<PAD
project fletx_grammar {
    version     = "0.1.0"
    froglet     = "0.1"
    include std
    capabilities fs env process
    capability process "The folder a relative path starts from"
    capability env
    capability fs "/"
}
PAD
# Files small enough for the VM, one in several of each folder. Those that show a mistake are left to the cases.
(cd "$root" && for folder in Examples:1 Site:16 Tools:3 Froglet.Registry:2; do
    [ -d "${folder%:*}" ] || continue
    find "${folder%:*}" -name '*.fletx' -size -10k -not -path '*/tests/*' -not -path '*/wrong*' -not -path '*/diagnostics/*' \
        -not -path '*/expressions/markup/*' -not -path '*/data/programs/*' | LC_ALL=C sort | awk -v n="${folder#*:}" 'NR % n == 0' | head -30
done) > "$work/files.txt"
cd "$work/src"
export PROOF_CASES="$here/fletx_grammar" PROOF_KINDS="$work/kinds.txt" PROOF_ROOT="${PROOF_INPUT:-$root}" PROOF_LIST="${PROOF_LIST:-$work/files.txt}"
export PROOF_LAST="$work/last.fletx"
export PROOF_GRAMMAR="${GRAMMAR_FOLDER:-$root/Tools/FletSelfHost/Bundled/froglet.grammar}/fletx.fgram"
PROOF_RULES=$(awk '$1 == "pass" || $1 == "code" { $1 = ""; print }' "$here/fletx_grammar/kinds.txt" | tr '\n' ' ')
export PROOF_RULES
# Runs the driver, and stops it with all it started when it holds more than 1,000 MB or uses more than 100 s of processor time: a
# parser that never ends fills the memory of the machine in less than a minute.
guarded() {
    set -m
    (ulimit -t 100 2> /dev/null || true; PROOF=$1 exec $frog --entry main main.flet > "$work/$1.txt" 2> "$work/errors.txt") &
    local group=$! held
    set +m
    while kill -0 "$group" 2> /dev/null; do
        held=$(ps -axo pgid=,rss= | awk -v group="$group" '$1 == group { sum += $2 } END { print int(sum / 1024) }')
        if [ "$held" -gt 1000 ]; then kill -9 -- "-$group" 2> /dev/null || true; fi
        sleep 0.5
    done
    wait "$group" 2> /dev/null
}
status=0
for proof in cases markup check; do
    ended=0
    guarded "$proof" || ended=$?
    [ "$ended" = 0 ] || status=1
    if [ "$ended" -gt 128 ]; then
        echo "FAIL $proof: stopped, too long or too large. Does the parser end on this text?"
        cat "$PROOF_LAST"
    fi
    grep -A5 '^error' "$work/errors.txt" | head -60 || true
    grep -v '^[=-]	' "$work/$proof.txt" | grep -v '^[0-9]*$' || status=1
done
[ "$status" = 0 ] && echo "fletx_grammar: ok" || echo "fletx_grammar: FAILED"
exit $status
