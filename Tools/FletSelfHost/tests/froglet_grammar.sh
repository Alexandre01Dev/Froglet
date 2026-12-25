#!/usr/bin/env bash
# Froglet's own grammar (Bundled/froglet.grammar/froglet.fgram) reads the language of Parser.flet, to the same tree: both run
# in one program, and the lists of (kind, start, end) of their nodes are compared.
#   froglet_grammar/accepted.cases  texts of every form, that must read alike; every rule of the grammar must serve in one
#                                   the parser must also end on each with a token less, twice or last
#   froglet_grammar/refused.cases   texts that both must refuse
#   froglet_grammar/known.cases     the differences there are, each with its reason
#   froglet_grammar/library.cases   what the pieces that froglet.fgram leaves out add to it
#   froglet_grammar/languages/      three small languages made of the pieces, with the Froglet that they give
#   and about 100 files of the repository, their text given back to the character
# A form that changes in Parser.flet changes in its piece, and gets a case here.
#
#   FROG="<a frog, its arguments>" bash Tools/FletSelfHost/tests/froglet_grammar.sh [work folder]
#
# FROG runs the driver, `$CSFROG run --vm` when it is not set. GRAMMAR_FOLDER is another folder of pieces to try.
# PROOF_LIST may point to an absolute path to a list of files under PROOF_INPUT.
set -euo pipefail
frog=${FROG:-${CSFROG:?set FROG to a command that runs a .flet file, or CSFROG to the C# frog} run --vm}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
work=$(cd "$work" && pwd -P)
cp "$here"/froglet_grammar/*.flet "$work/src/"
cat > "$work/src/project.pad" <<PAD
project froglet_grammar {
    version     = "0.1.0"
    froglet     = "0.1"
    include std
    capabilities fs env process
    capability process "The folder a relative path starts from"
    capability env
    capability fs "/"
}
PAD
# Files small enough for the VM, one in several of each folder: the same ones as long as the folder does not change.
(cd "$root" && for folder in Tests/Froglet.Corpus:3 Tests/Froglet.Conformance:5 Examples/Froglet:7 Packages:3 Examples/modular:3; do
    find "${folder%:*}" -name '*.flet' -size -8k | LC_ALL=C sort | awk -v n="${folder#*:}" 'NR % n == 0' | head -30
done) > "$work/files.txt"
cd "$work/src"
export PROOF_CASES="$here/froglet_grammar" PROOF_KINDS="$here/froglet_grammar/kinds.txt" PROOF_ROOT="${PROOF_INPUT:-$root}" PROOF_LIST="${PROOF_LIST:-$work/files.txt}"
export PROOF_LAST="$work/last.flet"
export PROOF_GRAMMAR="${GRAMMAR_FOLDER:-$root/Tools/FletSelfHost/Bundled/froglet.grammar}/froglet.fgram"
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
for proof in cases check; do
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
[ "$status" = 0 ] && echo "froglet_grammar: ok" || echo "froglet_grammar: FAILED"
exit $status
