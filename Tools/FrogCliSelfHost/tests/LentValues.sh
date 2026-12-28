#!/usr/bin/env bash
# LentValues.sh <native frog> <scratch folder>
# A value read out of what holds it keeps a count, or its holder outlives it: a part of a record, the cell made of a small record for
# an Any, the place of a key. Each program of lent_values/ prints its .txt, as it comes and with no pool, over memory that is
# scribbled on, and leaves no cell. One with a .refuse is run again with each of its allocations refused: it ends by itself and loses nothing,
# which it measures itself (memory.bytes): FROGLET_LEAK_REPORT speaks when a world is closed, and a program ends without closing its own.
# That is judged under AddressSanitizer, the code of the program included: a cell given back twice, or a word of the frame that was never written, seldom shows by itself.
# Exit 1: a program answers wrong or crashes, and only that. 3: the test itself could not be made (a build that fails).
set -Eeuo pipefail
trap 'exit 3' ERR
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d "$2/lent-values.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_KINDS=0
unset FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
export FROGLET_MEMORY_QUOTA=268435456
wrong() { echo "$name: $*" >&2; cat "$work/err" >&2; exit 1; }
# Runs the program, whose whole answer has to be its .txt.
right() {
    local rc=0
    "$work/$name" > "$work/got" 2> "$work/err" || rc=$?
    [ "$rc" = 0 ] || wrong "exit $rc"
    # FROGLET_LEAK_REPORT; the system's malloc has lines of its own there.
    ! grep -q "still alive" "$work/err" || wrong "cells left"
    cmp -s "${source%.flet}.txt" "$work/got" || { diff -u "${source%.flet}.txt" "$work/got" >&2 || true; wrong "another answer"; }
}
root="${FROG_REPO_ROOT:-$here/../../..}"; native="$root/Froglet/Native" own="$root/Tools/FletLlvm/runtime"
runtime=("$work/froglet-rt.o" "$work/fletllvm-full-rt.o")
for file in "$native/froglet-rt.c" "$own/fletllvm-full-rt.c"; do
    "${CC:-clang}" -std=c11 -O1 -g -w -fsanitize=address -D_GNU_SOURCE -DFROGLET_STANDALONE=1 -DFROGLET_SHORT_CELLS=1 -DFROGLET_TRACK_ALLOCATIONS \
        -I "$native" -I "$own" -c "$file" -o "$work/$(basename "$file" .c).o"
done
for source in "$here"/lent_values/*.flet; do
    name=$(basename "$source" .flet)
    cp "$source" "$work/$name.flet"
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --release --no-cache "$work/$name.flet" -o "$work/$name" > "$work/build" 2>&1 || { cat "$work/build" >&2; echo "$name: not built" >&2; exit 3; }
    right
    FROGLET_GC_THRESHOLD=1 FROGLET_POOL_CAPACITY=0 MallocScribble=1 MallocPreScribble=1 MALLOC_PERTURB_=165 FROGLET_LEAK_REPORT=1 right
    if [ -f "${source%.flet}.refuse" ]; then
        rm -rf "$work/ir"; mkdir "$work/ir"; cp "$source" "$work/ir/main.flet"
        (cd "$work/ir" && HOME="$work/ir" USERPROFILE="$work/ir" "$frog" build --native --release --no-cache --keep-ir main.flet -o app) > "$work/build" 2>&1 || { cat "$work/build" >&2; exit 3; }
        module=$(find "$work/ir" -name module.ll)
        [ -s "$module" ] || { echo "$name: no code kept" >&2; exit 3; }
        # Each word of its frame starts as garbage: one that is read before it is written, on the way out of a refusal, stops the program.
        awk '/^define .*\{$/ { sub(/\{$/, "sanitize_address {") } { print } /^  %[^ ]+ = alloca i64$/ { print "  store i64 6148914691236495366, ptr " $1 }' \
            "$module" > "$work/watched.ll"
        [ "$(grep -c "^  store i64 6148914691236495366" "$work/watched.ll")" -gt 0 ] || { echo "$name: no frame filled" >&2; exit 3; }
        grep -q "sanitize_address {" "$work/watched.ll" || { echo "$name: no function watched" >&2; exit 3; }
        "${CC:-clang}" -O1 -g -w -fsanitize=address -Wno-override-module "$work/watched.ll" "${runtime[@]}" -lm -lpthread -o "$work/watched"
        for ((at = 1; at <= 90; at++)); do
            rc=0
            ASAN_OPTIONS=detect_leaks=0:abort_on_error=0:exitcode=99 FROGLET_GC_THRESHOLD=1 FROGLET_POOL_CAPACITY=0 FROGLET_LEAK_REPORT=1 \
                FROGLET_FAIL_ALLOC_AT=$at "$work/watched" > "$work/got" 2> "$work/err" || rc=$?
            if [ "$rc" -gt 2 ] || grep -q BROKEN "$work/got" || { [ "$rc" = 0 ] && grep -q "still alive" "$work/err"; }; then
                cat "$work/got" >&2; wrong "allocation $at refused, exit $rc"
            fi
        done
    fi
    echo "lent values: $name"
done
# And programs made at random, of which what they have to print is worked out apart.
python3 -B "$here/LentPrograms.py" "$frog" "$work" || exit $?
