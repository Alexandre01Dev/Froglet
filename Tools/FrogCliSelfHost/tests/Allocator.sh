#!/usr/bin/env bash
# Which allocator a native program and a library are built with (Docs/froglet/memory.md, src/Cli/Allocator.flet).
#
#   bash Tools/FrogCliSelfHost/tests/Allocator.sh <native frog> <work folder>
#
# A program whose project asks for mimalloc, then with each thing that speaks before the project: FROGLET_MIMALLOC, then
# --malloc. Whether a program has mimalloc is what mimalloc itself says under MIMALLOC_VERBOSE=1. Then what is refused, and
# a C library on mimalloc, called from C, which exports none of its names.
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: Allocator.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export FROG_REPO_ROOT="$root" HOME="$work/home" USERPROFILE="$work/home"
unset FROGLET_MIMALLOC FROGLET_MIMALLOC_DIR
cc=${CC:-clang}
project="$work/project"
rm -rf "$project" "$work/lib"
mkdir -p "$work/home" "$project"
cat > "$project/project.pad" <<'PAD'
project allocated {
    include std
    allocator = mimalloc
}
PAD
cat > "$project/main.flet" <<'FLET'
include std.parallel as parallel;

class Row { var name: String = ""; var cells: List<Float> = []; }

fun fill(n: Int): Int {
    List<Row> rows = [];
    for (i in 0..n) {
        Row row = Row();
        row.name = "row ${i}";
        for (k in 0..(i % 50)) { row.cells.add(1.5 * k); }
        rows.add(row);
    }
    var total = 0;
    for (row in rows) { total += row.name.length + row.cells.length; }
    return total;
}

fun squares() {
    List<Int> found = await parallel.map([1, 2, 3, 4], fun(x: Int): Int { return x * x; });
    print(found);
}

print(fill(3000));
squares().detach();
FLET
cat > "$project/greeting.flet" <<'FLET'
export fun greet(name: String): String { return "Hello " + name; }
FLET
said='96390
[1, 4, 9, 16]'

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-400)"
    fi
}

has() { # <label> <mimalloc|malloc> <options of frog build...>
    local label=$1 wanted=$2 out got=malloc
    shift 2
    rm -f "$project/program"
    out=$(cd "$project" && "$frog" build --native --quiet -o program "$@" main.flet 2>&1 && MIMALLOC_VERBOSE=1 ./program 2> "$work/stderr.txt")
    grep -q '^mimalloc: ' "$work/stderr.txt" 2> /dev/null && got=mimalloc
    [ "$out" = "$said" ] && [ "$got" = "$wanted" ]
    check "$label" $? "on $got: $out"
}

refuses() { # <label> <text> <options of frog build...>
    local label=$1 text=$2 out
    shift 2
    out=$(cd "$project" && "$frog" build --native --quiet -o refused "$@" main.flet 2>&1)
    [ $? != 0 ] && case $out in *"$text"*) true ;; *) false ;; esac
    check "$label" $? "$out"
}

has "the project's line" mimalloc
FROGLET_MIMALLOC=0 has "FROGLET_MIMALLOC=0 before the project's line" malloc
FROGLET_MIMALLOC=0 has "--malloc mimalloc before FROGLET_MIMALLOC" mimalloc --malloc mimalloc
has "--malloc malloc before the project's line" malloc --malloc malloc
refuses "another name" "--malloc 'fast' is not an allocator: malloc or mimalloc." --malloc fast
FROGLET_MIMALLOC_DIR="$work/nowhere" refuses "no sources, asked by the project" "allocator = mimalloc: mimalloc's sources were not found"
FROGLET_MIMALLOC_DIR="$work/nowhere" refuses "no sources, asked by the command" "--malloc: mimalloc's sources were not found" --malloc mimalloc

out=$(cd "$project" && "$frog" build --lib --quiet --name greeting -o "$work/lib" greeting.flet 2>&1)
cat > "$work/host.c" <<'C'
#include <stdio.h>
#include "greeting.h"
int main(void) {
    greeting_runtime *runtime;
    greeting_string text;
    if (greeting_runtime_create(&runtime) != 0 || greeting_greet(runtime, "Ada", 3, &text) != 0)
        return 1;
    printf("%.*s\n", (int)text.length, text.utf8);
    greeting_string_free(&text);
    greeting_runtime_destroy(runtime);
    return 0;
}
C
built=$("$cc" -I"$work/lib" "$work/host.c" "$work/lib/libgreeting.a" -lm -lpthread -o "$work/host" 2>&1)
answer=$(MIMALLOC_VERBOSE=1 "$work/host" 2> "$work/stderr.txt")
[ "$answer" = "Hello Ada" ] && grep -q '^mimalloc: ' "$work/stderr.txt"
check "a library on mimalloc, called from C" $? "$out $built $answer"
names=$(nm -g "$work/lib/libgreeting.a" 2> /dev/null | grep -c ' [TDSBR] _*mi_')
[ "$names" = 0 ]
check "it exports none of mimalloc's names" $? "$names names"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
