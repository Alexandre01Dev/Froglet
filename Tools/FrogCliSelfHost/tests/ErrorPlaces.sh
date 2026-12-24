#!/usr/bin/env bash
# ErrorPlaces.sh <frog> <work folder>: where a program that `frog run` or `frog test` starts fails, shown as the compiler
# shows an error (Cli/Places.flet, fletllvm-places.h): the file, the line, what of it. The programs of error_places/ and the
# answers of the C# frog to them (but shown.flet, which says why), which keep the order of what it prints on both outputs;
# what an Error says of its file and whether two are equal, which follows from where each was made. A program that
# `frog build` makes says no place.
# Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: ErrorPlaces.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd -P)
[ -z "$(ls -A "$work")" ] || { echo "ErrorPlaces.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$here/../../.." && pwd) HOME=$work USERPROFILE=$work
cp -R "$here"/error_places "$work/programs"
cd "$work/programs" || exit 1

all=0 bad=0
check() { # <what it says> <got> <wanted>
    all=$((all + 1))
    if diff "$3" "$2" > "$2.diff"; then echo "ok    $1"
    else bad=$((bad + 1)); echo "FAIL  $1"; head -20 "$2.diff"; fi
}

for file in *.expected; do
    name=${file%.expected}
    case $name in sums_test | refused | bundled) continue ;; esac
    "$frog" run "$name.flet" > "$name.out" 2>&1
    echo "exit $?" >> "$name.out"
    check "$name.flet" "$name.out" "$file"
done

"$frog" run bundled.flet > bundled.all 2>&1
echo "exit $?" >> bundled.all
sed -n '/^count/,$p' bundled.all > bundled.out
check "bundled.flet, after the compiler's warning" bundled.out bundled.expected

"$frog" run --release lines.flet > lines.fast 2>&1
echo "exit $?" >> lines.fast
check "lines.flet, compiled for speed" lines.fast lines.expected
(cd lib && "$frog" run ../tabs.flet 2>&1) > tabs.far
sed "s,--> ,--> $work/programs/," tabs.expected | grep -v '^exit' > tabs.whole
check "a file outside the current folder, by its whole path" tabs.far tabs.whole

"$frog" run refused.flet 2>&1 | sed -e '/^$/d' -e '/^error: Compilation failed/,$d' > refused.out
sed -e '/^$/d' -e '/^error: Compilation failed/,$d' refused.expected > refused.want
check "an error of the compiler: the same margin, tabs and length" refused.out refused.want

timed() { sed -E 's/\([0-9]+ m?s\)$/(T)/' "$1"; }
"$frog" test sums_test.flet > sums.raw 2>&1
echo "exit $?" >> sums.raw
timed sums.raw > sums.out
timed sums_test.expected > sums.want
check "the tests that fail say where" sums.out sums.want

"$frog" build --native path.flet -o path > path.build 2>&1
grep -c "^warning FLETC1502: A native program has no Error.filePath" path.build > path.warned
echo 1 > one
check "frog build warns of Error.filePath" path.warned one
"$frog" build --native thrown.flet -o thrown > thrown.build 2>&1
./thrown > thrown.built 2>&1
echo "LIB: from the library" > thrown.want
check "a program that frog build made says no place" thrown.built thrown.want

echo "$((all - bad)) of $all checks passed"
[ "$bad" = 0 ]
