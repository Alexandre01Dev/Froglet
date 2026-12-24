#!/usr/bin/env bash
# Programs.sh <frog> <work folder>: the programs a native program starts with std.process (FROGLET_SPEC.md, std.process).
# One that is held to its project.pad starts them as the C# frog does, whose answers are programs/held/main.txt: no input,
# nothing shown, 30 seconds and 1 MiB at most, and the same words when they fail. One that asks for `capability
# froglet-native`, as frog itself, lends them its terminal and waits for as long as they take. Prints one line a check;
# about a minute, for the program that is stopped at the end of its time.
set -u
[ $# -eq 2 ] || { echo "usage: Programs.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd -P)
[ -z "$(ls -A "$work")" ] || { echo "Programs.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root HOME=${FROG_TEST_HOME:-$work}
cp -R "$here"/programs/. "$work/"

all=0 bad=0
check() {
    all=$((all + 1))
    if diff "$2" "$3" > "$work/diff.txt"; then echo "ok    $1"
    else bad=$((bad + 1)); echo "FAIL  $1"; head -20 "$work/diff.txt" | cut -c1-300; fi
}

cd "$work/held" || exit 1
"$frog" run main.flet > said.txt 2>&1
sed "s,$work/held,<here>,g" said.txt > main.out
check "a program held to its project.pad starts others as the C# frog does" main.txt main.out
pgrep -f "sleep 4321" > left.txt
check "one stopped at the end of its time is stopped with all it started" /dev/null left.txt

cd "$work/own" || exit 1
printf 'one\ntwo\n' | "$frog" run main.flet > main.out 2>&1
check "a command-line tool lends its terminal to those it starts" main.txt main.out

echo "$((all - bad)) of $all"
[ "$bad" -eq 0 ]
