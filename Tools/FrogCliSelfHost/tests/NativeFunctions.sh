#!/usr/bin/env bash
# NativeFunctions.sh <frog> <work folder>: what a native program may ask of its runtime. std.json and the members that
# were missing answer as the documents say. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: NativeFunctions.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "NativeFunctions.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root HOME=$work
cp -R "$here"/native_functions/. "$work/"
cd "$work" || exit 1

all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; }

for name in json texts workers trace memory; do
    "$frog" run "$name.flet" > "$name.out" 2>&1
    if diff "$name.txt" "$name.out" > "$name.diff"; then pass "$name.flet prints what it should"
    else fail "$name.flet prints what it should"; head -20 "$name.diff"; fi
done
"$frog" build --native json.flet -o json.bin > build.txt 2>&1 && ./json.bin > json.out 2>&1
if diff json.txt json.out > json.diff; then pass "and built, not only run"; else fail "and built, not only run"; head -5 build.txt json.diff; fi

echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
