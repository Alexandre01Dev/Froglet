#!/usr/bin/env bash
# Every probe program (Tools/FletSelfHost/tests/backends/probes, Tools/FletLlvm/probes) does the same thing whether
# fletobj (Tools/FletLlvm/runtime/fletobj.c) or clang -O2 writes its objects: same output, same exit code, same error
# code. On Linux x86-64 and ARM64 fletobj is asked for with FROG_FLETOBJ=1: this is the test to pass there before it becomes the
# default (HANDOVER-fast-native.md). On a Mac it writes the units of --dev builds: those are compared with clang's.
#
#   bash Tools/FrogCliSelfHost/tests/FletobjProbes.sh <native frog> [work folder] [programs at once, 4]
#
# Last line: "FletobjProbes.sh: N of N programs". About 10 minutes with 4 at once.
set -u
usage="usage: FletobjProbes.sh <native frog> [work folder] [programs at once]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${2:-$(mktemp -d /tmp/fletobjprobes.XXXXXX)}
mkdir -p "$work/src" "$work/out"
work=$(cd "$work" && pwd)
dev=""
[ "$(uname -s)" = Darwin ] && dev=--dev
export FROG_REPO_ROOT="$root" FROG_JOBS=1 FROG_FLETOBJ=1 frog work dev
unset FROG_DEV_OPT
cp "$root"/Tools/FletSelfHost/tests/backends/probes/* "$root"/Tools/FletLlvm/probes/* "$work/src/"

does() {
    # does <program> <text file>: what it prints, its exit code, the code of its error
    (cd "$work/src" && "$1" > "$2.out" 2> "$2.err" < /dev/null)
    code=$?
    { cat "$2.out"; echo "exit $code"; grep -v '^warning' "$2.err" | grep -o -m1 'FLET[A-Z]*[0-9][0-9]*'; } | tr -d '\r' > "$2"
}
one() {
    name=$(basename "$1" .flet)
    out="$work/out/$name"
    # One folder of units a way: the second build must not reuse the objects of the first.
    HOME="$work/home1" USERPROFILE="$work/home1" "$frog" build --native $dev --verbose -o "$out.exe" "$1" > "$out.log" 2>&1 < /dev/null
    built=$?
    HOME="$work/home2" USERPROFILE="$work/home2" "$frog" build --native --clang -o "$out.clang.exe" "$1" > "$out.clang.log" 2>&1 < /dev/null
    if [ $built != $? ]; then
        echo "FAIL $name: $(grep -m1 error "$out.log" "$out.clang.log")"
        return
    fi
    if [ $built = 0 ]; then
        written=$(grep -o 'fletobj wrote [0-9][0-9]* of [0-9][0-9]*' "$out.log" | awk '{ print ($3 > 0 && $3 == $5 ? "all" : "some") }')
        if [ -z "$written" ]; then
            echo "FAIL $name: no fletobj count; both builds may have used clang"
            return
        fi
        [ "$written" = all ] || { echo "FAIL $name: $(grep -m1 'fletobj' "$out.log")"; return; }
        does "$out.exe" "$out.txt"
        does "$out.clang.exe" "$out.clang.txt"
        cmp -s "$out.txt" "$out.clang.txt" || { echo "FAIL $name: $(diff "$out.txt" "$out.clang.txt" | sed -n 2p)"; return; }
    fi
    rm -f "$out".*
    rm -rf "$work"/home[12]/.frog/cache/selfhost-rt/work_"$name"-* "$work"/home[12]/.frog/cache/selfhost-rt/builds/"$name"-*
    echo "ok   $name"
}
export -f one does
mkdir -p "$work/home1" "$work/home2"
first=$(ls "$work"/src/*.flet | head -1)
one "$first" > "$work/result" # alone: it compiles the runtime, once for all
ls "$work"/src/*.flet | sed 1d | xargs -P "${3:-4}" -I{} bash -c 'one "$1"' _ {} >> "$work/result"
grep -v '^ok' "$work/result"
passed=$(grep -c '^ok' "$work/result")
total=$(grep -c . "$work/result")
echo "FletobjProbes.sh: $passed of $total programs"
[ "$passed" = "$total" ]
