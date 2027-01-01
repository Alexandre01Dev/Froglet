#!/usr/bin/env bash
# Programs drawn at random (random_programs.py: numbers, texts, structs, records, enums, classes, closures, lists, maps,
# loops, errors) do the same thing whether fletobj (Tools/FletLlvm/runtime/fletobj.c) or clang writes their objects: same
# output, same exit code. What the probes of FletobjProbes.sh do not think of. On Linux fletobj is asked for with
# FROG_FLETOBJ=1, as there.
#
#   bash Tools/FrogCliSelfHost/tests/RandomPrograms.sh <native frog> [first seed, 1] [last seed, 60] [programs at once, 4]
#
# Last line: "RandomPrograms.sh: N of N programs". About a minute for 60. A program that differs is kept, with its
# number, in the work folder it says: random_programs.py <number> <file> draws it again.
set -u
usage="usage: RandomPrograms.sh <native frog> [first seed] [last seed] [programs at once]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d "${TMPDIR:-/tmp}/randomprograms.XXXXXX")
export FROG_REPO_ROOT=$(cd "$here/../../.." && pwd) FROG_JOBS=1 FROG_FLETOBJ=1 frog here work
unset FROG_DEV_OPT
mkdir -p "$work/home1" "$work/home2"

ends() { perl -e 'alarm 60; exec @ARGV' "$1" > "$2" 2>&1 < /dev/null; echo "exit $?" >> "$2"; }
one() {
    p="$work/random$1"
    python3 -I "$here/random_programs.py" "$1" "$p.flet"
    HOME="$work/home1" USERPROFILE="$work/home1" "$frog" build --native --dev --verbose -o "$p.exe" "$p.flet" > "$p.log" 2>&1 < /dev/null &&
        HOME="$work/home2" USERPROFILE="$work/home2" "$frog" build --native --dev --clang -o "$p.clang.exe" "$p.flet" > "$p.clang.log" 2>&1 < /dev/null || {
        echo "FAIL $1: $(grep -h -m1 error "$p.log" "$p.clang.log" 2> /dev/null)"
        return
    }
    grep -q 'fletobj wrote [1-9]' "$p.log" || { echo "FAIL $1: $(grep -m1 fletobj "$p.log")"; return; }
    ends "$p.exe" "$p.out"
    ends "$p.clang.exe" "$p.clang.out"
    cmp -s "$p.out" "$p.clang.out" || { echo "FAIL $1: $(diff "$p.out" "$p.clang.out" | sed -n 2p)"; return; }
    rm -rf "$p".* "$work"/home[12]/.frog/cache/selfhost-rt/work_random"$1"-* "$work"/home[12]/.frog/cache/selfhost-rt/builds
    echo "ok   $1"
}
export -f one ends
first=${2:-1}
one "$first" > "$work/result" # alone: it compiles the runtime, once for all
seq $((first + 1)) "${3:-60}" | xargs -P "${4:-4}" -I{} bash -c 'one "$1"' _ {} >> "$work/result"
grep -v '^ok' "$work/result"
passed=$(grep -c '^ok' "$work/result")
total=$(grep -c . "$work/result")
echo "RandomPrograms.sh: $passed of $total programs"
if [ "$passed" = "$total" ]; then rm -rf "$work"; else echo "kept in $work" >&2; exit 1; fi
