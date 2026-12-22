#!/usr/bin/env bash
# The reader of C headers (Tools/FletSelfHost/Foreign/) against the C compiler, on the libraries installed on this machine:
# frog reads each header, writes the calls of all its functions, and the compiler holds every type it read to its own. Then a
# program imports each header.
#
#   Tools/FrogCliSelfHost/tests/ForeignHeaders.sh <frog> <work folder> [file of header names]
#
# Without a file: the headers of Homebrew's packages, or those of /usr/include and /usr/local/include. Allowed not to pass: a C++
# header, and one that asks for a macro (`#error`), which frog must refuse with FLET1393; sqlite3ext.h, whose functions are macros of
# an extension. $CC is the C compiler (clang).
set -u
usage="usage: ForeignHeaders.sh <frog> <work folder> [file of header names]"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work/home" "$work/shims" "$work/programs"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}" CC="${CC:-clang}" frog work root
if [ -n "${3:-}" ]; then
    cp "$3" "$work/names"
else
    folders=(/opt/homebrew/opt/*/include)
    [ -d "${folders[0]}" ] || folders=(/usr/include /usr/local/include)
    for folder in "${folders[@]}"; do
        (cd "$folder" 2> /dev/null || exit 0
        ls ./*.h 2> /dev/null | sed 's|^\./||' | head -3
        for inner in */; do inner=${inner%/}; [ -f "$inner/$inner.h" ] && echo "$inner/$inner.h"; done)
    done | sort -u > "$work/names"
fi
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here/foreign_headers.flet" "$work/src/"
"$frog" build --native --dev "$work/src/foreign_headers.flet" -o "$work/driver" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
"$work/driver" "$work/names" "$work/shims" > "$work/read.txt" || { echo "FAIL the reader stopped after: $(tail -1 "$work/read.txt")"; exit 1; }

judge() { # <n>: its shim compiles, and a program imports it
    local n=$1 options=() folder name
    name=$(sed -n "${n}p" "$work/names")
    [ -f "$work/shims/h$n.c" ] || { echo "FAIL $name: not read"; return; }
    while IFS= read -r folder || [ -n "$folder" ]; do [ -n "$folder" ] && options+=(-idirafter "$folder"); done < "$work/shims/h$n.args"
    mkdir -p "$work/programs/$n"
    printf 'import c "%s" as it\nprint("ok");\n' "$name" > "$work/programs/$n/main.flet"
    if ! "$frog" check --no-fix "$work/programs/$n/main.flet" > "$work/programs/$n/out" 2>&1; then
        if grep -q '^error FLET' "$work/programs/$n/out" && ! grep '^error FLET' "$work/programs/$n/out" | grep -qv FLET1393; then
            echo "ok   $name: refused, $(grep -m1 -oE 'This header is C\+\+|The C compiler stops here' "$work/programs/$n/out")"
        else
            echo "FAIL $name: $(grep -m1 '^error' "$work/programs/$n/out" | cut -c1-200)"
        fi
    elif "$CC" -O0 -UNDEBUG -Wno-everything -I"$root/Tools/FletLlvm/runtime" "${options[@]}" -c "$work/shims/h$n.c" -o "$work/shims/h$n.o" > "$work/shims/h$n.err" 2>&1; then
        rm -f "$work/shims/h$n.o"
        echo "ok   $name: $(cut -f3 <(sed -n "${n}p" "$work/read.txt"))"
    elif [ "$name" = sqlite3ext.h ]; then
        echo "ok   $name: the functions of an extension, not of a program"
    else
        echo "FAIL $name: $(grep -m1 'error:' "$work/shims/h$n.err" | cut -c1-240)"
    fi
}
export -f judge
seq 1 "$(wc -l < "$work/names")" | xargs -P 4 -I{} bash -c 'judge {}' > "$work/verdicts"
sort "$work/verdicts" | grep -v '^ok' ; grep refused "$work/verdicts" | sort
echo "$(grep -c '^ok' "$work/verdicts") of $(wc -l < "$work/names" | tr -d ' ') headers, $(awk -F'\t' '{split($3, a, " "); n += a[1]} END {print n}' "$work/read.txt") functions"
! grep -q '^FAIL' "$work/verdicts"
