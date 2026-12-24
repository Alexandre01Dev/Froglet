#!/usr/bin/env bash
# LibraryMemory.sh <frog> <work folder>: the cycles that the calls of a library leave (froglet_gc_after_call). A
# library that keeps little is collected as each call returns. One that keeps much (200,000 things here) is not walked
# for each call, and holds no more for that than a quarter of itself and 1 MiB. What waits is freed when the host
# collects at rest. Needs clang. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: LibraryMemory.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "LibraryMemory.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$here/../../.." && pwd) HOME=$work
cp "$here"/library_memory/* "$work/"
case "$(uname)" in Darwin) so=dylib ;; *) so=so ;; esac

all=0 bad=0
check() { # <name> <condition of awk on the values before, most, rested, collections, freed> <case>
    all=$((all + 1))
    if awk -v name="$3" '$1 == name { for (i = 2; i <= NF; i++) { split($i, a, "="); v[a[1]] = a[2] } found = 1 }
        END { before = v["before"]; most = v["most"]; rested = v["rested"]
              collections = v["collections"]; freed = v["freed"]
              exit !(found && ('"$2"')) }' "$work/said.txt"; then
        echo "ok    $1"
    else
        bad=$((bad + 1)); echo "FAIL  $1: $(grep "^$3 " "$work/said.txt")"
    fi
}

# (On a Mac the static archive it makes last may fail: the shared library is what is used.)
(cd "$work" && "$frog" build --lib page.flet -o lib) > "$work/build.txt" 2>&1
if ! clang -O1 -I "$work/lib" "$work/host.c" "$work/lib/libpage.$so" -Wl,-rpath,"$work/lib" -o "$work/host" \
        > "$work/clang.txt" 2>&1; then
    tail -5 "$work/build.txt" "$work/clang.txt"; echo "FAIL  the library and its host are built"; exit 1
fi
"$work/host" > "$work/said.txt" 2>&1 || { cat "$work/said.txt"; echo "FAIL  the host runs"; exit 1; }

check "a library that keeps little is collected as each of 1,000 calls returns" "collections == 1000 && most - before < 1024" small
check "one that keeps 200,000 things is not walked for each of 10,000 calls" "collections >= 1 && collections <= 10" large
check "it holds a quarter and 1 MiB at most beside what it keeps" "most <= before * 1.25 + 1048576 + 65536" large
check "every cycle of the 10,000 calls is freed in the end" "freed == 400000 && rested - before < 65536" large
check "200,000 calls that each leave a cycle: 1 KiB more at most for one that keeps little" \
    "most - before < 1024 && freed == 400000" small-long
check "and a quarter and 1 MiB at most for one that keeps much, all freed in the end" \
    "most <= before * 1.25 + 1048576 + 65536 && freed == 400000 && rested - before < 65536" large-long
check "a click that leaves a cycle of 5,000 things is not walked for" "collections == 0 && most > before" click
check "and gives it back when the host collects at rest" "freed == 5000 && rested <= before + 1024" click
check "with a quota, what waits takes half of the room left at most" "most <= before + 200000 + 1024 && freed == 400000" quota
sed 's/^/      /' "$work/said.txt"
echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
