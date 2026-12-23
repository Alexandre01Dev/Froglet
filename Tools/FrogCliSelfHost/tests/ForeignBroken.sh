#!/usr/bin/env bash
# Broken files of other languages (Tools/FletSelfHost/Foreign/): an editor asks at every key, and an opened folder is not to be
# trusted, so a reader may neither stop, nor go on for ever, nor write a module that is not Froglet.
#
#   Tools/FrogCliSelfHost/tests/ForeignBroken.sh <frog> <work folder> [first seed] [seeds] [files a seed]
#
# Takes the C, Rust, Python, Java and C# files of the examples and of tests/foreign, and some installed C headers, breaks them
# (foreign_broken.py) and reads each (foreign_broken.flet). Four seeds at a time; a broken file that fails is kept.
set -u
usage="usage: ForeignBroken.sh <frog> <work folder> [first seed] [seeds] [files a seed]"
frog=${1:?$usage}
work=${2:?$usage}
first=${3:-1}
seeds=${4:-6}
count=${5:-250}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}" here work count
python=$(command -v python3.14 || command -v python3.13 || command -v python3)
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here/foreign_broken.flet" "$work/src/"
rm -f "$work/driver"
"$frog" build --native --dev "$work/src/foreign_broken.flet" -o "$work/driver" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
sources=()
while IFS= read -r file; do sources+=("$file"); done < <(find "$root/Examples/Interop" "$here/foreign" -name '*.[ch]' -o -name '*.rs' -o -name '*.py' -o -name '*.java' -o -name '*.cs' | sort)
for header in /opt/homebrew/opt/sqlite/include/sqlite3.h /opt/homebrew/include/uv.h /opt/homebrew/include/zstd.h /usr/include/sqlite3.h /usr/include/zlib.h; do
    [ -f "$header" ] && sources+=("$header")
done
try() { # <seed>
    local folder="$work/seed$1"
    rm -rf "$folder"
    "$python" -I "$here/foreign_broken.py" "$1" "$folder" "$count" "${sources[@]}"
    timeout 100 "$work/driver" "$folder/names" > "$folder/read.txt" 2> "$folder/errors.txt"
    local code=$?
    grep -v '^ok' "$folder/read.txt" | cut -c1-300 | head -10
    [ "$code" = 0 ] || echo "STOPPED ($code) after $(tail -1 "$folder/read.txt")"
    echo "seed $1: $(grep -c '^ok' "$folder/read.txt") of $count read"
}
for ((seed = first; seed < first + seeds; seed++)); do
    try "$seed" > "$work/seed$seed.txt" &
    while [ "$(jobs -r | wc -l)" -ge 4 ]; do sleep 0.1; done
done
wait
failed=0
for ((seed = first; seed < first + seeds; seed++)); do
    cat "$work/seed$seed.txt"
    grep -q "^seed $seed: $count of $count read" "$work/seed$seed.txt" || failed=1
done
[ "$failed" = 0 ]
