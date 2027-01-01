#!/usr/bin/env bash
# CyclesFreed.sh <native frog> <work folder>: what the note of a build says, that Froglet finds the loops of a program while it runs and
# frees them, is true however it is built: a million of each kind (cycles_freed/loops.flet) leave under a megabyte held, and a peak under
# 32, by frog run, and by frog build with fletobj, with clang, with --dev and with --release; in two workers at once; in a library that C
# calls. The note is there where it must be. That the program does make such loops is shown too: with a threshold of the collector that is
# never reached, it holds hundreds of megabytes. Prints one line a check. About a minute.
set -u
[ $# -eq 2 ] || { echo "usage: CyclesFreed.sh <native frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "CyclesFreed.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$here/../../.." && pwd) HOME=$work
cp "$here"/cycles_freed/* "$work/"
cd "$work" || exit 1

all=0 bad=0
check() { # check <what> <file shown when it fails> <command...>
    local what=$1 shown=$2; shift 2
    all=$((all + 1))
    if "$@"; then echo "ok    $what"; else bad=$((bad + 1)); echo "FAIL  $what"; head -5 "$shown"; fi
}
note() { [ "$(grep -c '^note: some objects of this program may point at each other in a loop.*Froglet finds such loops while it runs, and frees them' "$1")" = "$2" ]; }
# The most a program took, in KB: /usr/bin/time's word, which each system writes its own way.
peak() {
    if [ "$(uname)" = Darwin ]; then /usr/bin/time -l "$@" > out.txt 2> time.txt; else /usr/bin/time -v "$@" > out.txt 2> time.txt; fi || return 1
    awk '/maximum resident/ { print int($1 / 1024) } /Maximum resident/ { print $NF }' time.txt
}
held() { sed -n 's/^held after each: \([0-9]*\) \([0-9]*\) \([0-9]*\) \([0-9]*\) KB.*/\1 \2 \3 \4/p' out.txt | tr ' ' '\n' | sort -n | tail -1; }
freed() { [ -n "$most" ] && [ "$most" -lt 32768 ] && [ -n "$kept" ] && [ "$kept" -lt 1024 ]; }

"$frog" run loops.flet > out.txt 2> said.txt
kept=$(held) most=0
check "frog run: the note, and ${kept:-nothing known} KB held at most" said.txt eval 'note said.txt 1 && freed'
for how in "" --dev --clang "--dev --clang" --release; do
    # shellcheck disable=SC2086
    "$frog" build --native $how -o loops loops.flet > built.txt 2>&1
    most=$(peak ./loops); kept=$(held)
    check "frog build ${how:-as it is}: the note, ${kept:-nothing known} KB held at most, a peak of ${most:-?} KB" built.txt eval 'note built.txt 1 && freed'
    "$frog" build --native $how -o workers workers.flet > built.txt 2>&1
    most=$(peak ./workers) kept=0
    check "the same in two workers: a peak of ${most:-?} KB" built.txt eval 'note built.txt 1 && freed && grep -q "999998, 999999" out.txt'
    "$frog" build --lib --shared $how -o lib library.flet > built.txt 2>&1 && ${CC:-clang} -Ilib host.c lib/liblibrary.* -Wl,-rpath,"$work/lib" -o host >> built.txt 2>&1
    most=$(./host | sed -n 's/^total 999998, peak \([0-9]*\) KB$/\1/p') kept=0
    check "a library of it, called from C: a peak of ${most:-?} KB" built.txt freed
done
export FROGLET_GC_THRESHOLD=1000000000 FROGLET_GC_IDLE_ONLY=1
most=$(peak ./loops)
check "where the collector never runs, the same program holds them all: a peak of ${most:-?} KB" time.txt eval '[ -n "$most" ] && [ "$most" -gt 131072 ]'

echo "$((all - bad)) of $all"
[ "$bad" -eq 0 ]
