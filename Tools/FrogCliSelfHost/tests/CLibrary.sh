#!/usr/bin/env bash
# Checks that `frog build --lib` of the Froglet-written frog keeps the public C contract, Docs/froglet/c-abi.md, the one
# the C# frog's C backend keeps: the C# frog's library is the reference. The example Examples/Froglet/c_library is
# built by both frogs; its UNCHANGED callers (main.c, scoring.py, rust/) run against each and must print the same; the
# Froglet-written frog's header must declare all that the reference's does, in the same words, and may add to it. Then one
# check per promise of the contract, each a small library of tests/clib/ and a small C caller, built by both frogs and run
# against both: the outputs must be the same, and the Froglet-written frog's must be the expected one where the check says
# what that is.
#
#   Tools/FrogCliSelfHost/tests/CLibrary.sh <native frog> <work folder>
#   Tools/FrogCliSelfHost/tests/CLibrary.sh <native frog> <C# frog> <work folder> [--write]
#
# Without a C# frog, the reference is what its libraries answered, kept in tests/clib/reference (--write writes it again; the one
# there is that of a0b41e274, on a Mac, 1 January 2027): the same checks.
# <native frog>: a native build of Tools/FrogCliSelfHost (selfcompile.sh). <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog.
# <work folder>: a new or empty folder. Needs clang (the LLVM backend's), python3 for the Python caller and cargo for
# the Rust one (each skipped, and said so, when missing). The C# frog's C library needs _GNU_SOURCE on Linux: it is
# given a clang that defines it (--cc). Prints one line per check and, last, "CLibrary.sh: N of M checks pass".
set -u
usage="usage: CLibrary.sh <native frog> [<C# frog>] <work folder> [--write, with a C# frog]"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
# The sides that are built: the reference's too with a C# frog, else its answers are those that are kept.
csfrog="" sides=new
if [ $# -ge 3 ]; then
    csfrog=$(cd "$(dirname "$2")" && pwd)/$(basename "$2") sides="ref new"
    shift
fi
work=${2:?$usage}
write=${3:-}
[ -z "$write" ] || { [ "$write" = --write ] && [ -n "$csfrog" ]; } || { echo "$usage" >&2; exit 2; }
root=$(cd "$(dirname "$0")/../../.." && pwd)
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "CLibrary.sh: $work is not empty" >&2
    exit 2
fi
example=$root/Examples/Froglet/c_library
kept=$here/clib/reference
mkdir -p "$work/home" "$work/bin" "$work/ref" "$work/new"
[ -n "$csfrog" ] || cp -R "$kept/." "$work/ref/"
# The native frog finds the runtime sources in the repository and keeps its object cache in this HOME.
# cargo and rustup keep using the real toolchain: only read from, and found through the HOME being replaced.
export RUSTUP_HOME=${RUSTUP_HOME:-$HOME/.rustup} CARGO_HOME=${CARGO_HOME:-$HOME/.cargo}
export FROG_REPO_ROOT=$root USERPROFILE=$work/home HOME=$work/home
printf '#!/bin/sh\nexec clang -D_GNU_SOURCE "$@"\n' > "$work/bin/clang-gnu"
chmod +x "$work/bin/clang-gnu"
case "$(uname)" in Darwin) so=dylib ;; *) so=so ;; esac

passed=0
total=0
check() {
    local name=$1 ok=$2 detail=${3:-}
    total=$((total + 1))
    if [ "$ok" = 1 ]; then
        passed=$((passed + 1))
        echo "ok    $name"
    else
        echo "FAIL  $name${detail:+ ($detail)}"
    fi
}

# build <which> <file.flet> <folder> [options...]: the library of a file, by the reference (ref) or the Froglet-written
# frog (new), in <folder>. Its output goes to <folder>.log.
build() {
    local which=$1 file=$2 out=$3
    shift 3
    if [ "$which" = ref ] && [ -z "$csfrog" ]; then return 0; fi
    if [ "$which" = ref ]; then
        timeout 300 "$csfrog" build --lib "$file" -o "$out" --cc "$work/bin/clang-gnu" "$@" > "$out.log" 2>&1
    else
        timeout 300 "$frog" build --lib "$file" -o "$out" "$@" > "$out.log" 2>&1
    fi
}

# caller <which> <lib folder> <caller.c> <exe> [more lib folders...]: a C caller linked against the static libraries.
caller() {
    local which=$1 lib=$2 source=$3 exe=$4
    shift 4
    local includes="-I$lib" archives
    archives=$(ls "$lib"/lib*.a 2>/dev/null)
    for more in "$@"; do
        includes="$includes -I$more"
        archives="$archives $(ls "$more"/lib*.a 2>/dev/null)"
    done
    # shellcheck disable=SC2086
    clang -std=c11 -Wall -Wextra -Werror $includes "$source" $archives -lm -o "$exe" > "$exe.log" 2>&1
}

# keeps <reference header> <new header>: every line of the reference's code (its comments aside) is in the new one, in the
# same order; what is missing is left in <new header>.missing.
keeps() {
    local kept
    for kept in "$1" "$2"; do
        # Block comments out, then the empty lines.
        awk '{ line = $0; out = ""; while (line != "") {
                if (inside) { at = index(line, "*/"); if (at == 0) { line = ""; } else { line = substr(line, at + 2); inside = 0; } }
                else { at = index(line, "/*"); if (at == 0) { out = out line; line = ""; } else { out = out substr(line, 1, at - 1); line = substr(line, at + 2); inside = 1; } }
            } sub(/[ \t]+$/, "", out); if (out != "") print out }' "$kept" > "$kept.code"
    done
    diff "$1.code" "$2.code" | grep '^<' > "$2.missing"
    [ ! -s "$2.missing" ]
}

# exported <library>: the names a library shows, static or shared, as C writes them. declared <header> <NAME>: those of the
# functions a header declares.
exported() {
    if [ "$so" = dylib ]; then
        nm -gU "$1" 2>/dev/null | awk 'NF == 3 { print $3 }' | grep -v '^__' | sed 's/^_//' | sort
    elif [ "${1##*.}" = a ]; then
        nm -g --defined-only "$1" 2>/dev/null | awk 'NF == 3 { print $3 }' | sort
    else
        nm -D --defined-only "$1" 2>/dev/null | awk 'NF == 3 { print $3 }' | sort
    fi
}
declared() {
    sed '/#ifdef FROGLET_TRACK_ALLOCATIONS/,/#endif/d' "$1" | sed -n "s/^$2_API [^(]*[ *]\\([A-Za-z0-9_]*\\)(.*/\\1/p" | sort
}

# ── the example: built by both, called by its unchanged callers ──
cp "$example/scoring.flet" "$work/scoring.flet"
build ref "$work/scoring.flet" "$work/ref/scoring"
refbuilt=$?
build new "$work/scoring.flet" "$work/new/scoring"
newbuilt=$?
[ -n "$csfrog" ] && reference="the C# frog builds the example" || reference="what the C# frog's example declared and printed is there"
check "reference: $reference" "$([ $refbuilt = 0 ] && [ -s "$work/ref/scoring/scoring.h" ] && echo 1)" "$work/ref/scoring.log"
check "the Froglet-written frog builds the example (static and shared)" \
    "$([ $newbuilt = 0 ] && [ -f "$work/new/scoring/libscoring.a" ] && [ -f "$work/new/scoring/libscoring.$so" ] && [ -f "$work/new/scoring/scoring.h" ] && echo 1)" "$work/new/scoring.log"
check "the header declares all that the reference's does, in the same words" \
    "$(keeps "$work/ref/scoring/scoring.h" "$work/new/scoring/scoring.h" && echo 1)" "missing: $work/new/scoring/scoring.h.missing"
for which in $sides; do
    caller "$which" "$work/$which/scoring" "$example/main.c" "$work/$which/scores"
    (cd "$work/$which" && timeout 60 ./scores > main.out 2>&1)
done
check "main.c, unchanged, against the static library: the reference's output" \
    "$(cmp -s "$work/ref/main.out" "$work/new/main.out" && [ -s "$work/new/main.out" ] && echo 1)" "$work/new/main.out"
if command -v python3 > /dev/null 2>&1; then
    for which in $sides; do
        timeout 60 python3 "$example/scoring.py" "$work/$which/scoring/libscoring.$so" > "$work/$which/python.out" 2>&1
    done
    check "scoring.py, unchanged, against the shared library: the reference's output" \
        "$(cmp -s "$work/ref/main.out" "$work/new/python.out" && echo 1)" "$work/new/python.out"
else
    echo "skip  scoring.py: no python3"
fi
if command -v cargo > /dev/null 2>&1; then
    # The crate is copied, so that its target folder is the work folder's; its sources are the repository's.
    cp -R "$example/rust" "$work/rust"
    for which in $sides; do
        (cd "$work/rust" && SCORING_LIB_DIR="$work/$which/scoring" CARGO_TARGET_DIR="$work/rust-target-$which" \
            timeout 300 cargo run --offline -q > "$work/$which/rust.out" 2> "$work/$which/rust.err")
    done
    check "the Rust caller, unchanged, against the static library: the reference's output" \
        "$(cmp -s "$work/ref/main.out" "$work/new/rust.out" && echo 1)" "$work/new/rust.err"
else
    echo "skip  rust/: no cargo"
fi
# Only the header's functions are visible: the runtime, CCMEL and the compiled module are local to the library.
declared "$work/new/scoring/scoring.h" SCORING > "$work/new/declared"
exported "$work/new/scoring/libscoring.a" > "$work/new/symbols"
exported "$work/new/scoring/libscoring.$so" > "$work/new/dynamic"
check "the static library shows the header's functions and nothing else ($(wc -l < "$work/new/declared" | tr -d ' ') of them)" \
    "$([ -s "$work/new/declared" ] && cmp -s "$work/new/declared" "$work/new/symbols" && echo 1)" "diff $work/new/declared $work/new/symbols"
check "the shared library shows the header's functions and nothing else" \
    "$([ -s "$work/new/declared" ] && cmp -s "$work/new/declared" "$work/new/dynamic" && echo 1)" "diff $work/new/declared $work/new/dynamic"

if [ "$so" = so ]; then
    soname() { readelf -d "$1" 2>/dev/null | sed -n 's/.*SONAME.*\[\(.*\)\].*/\1/p'; }
    check "the shared library has the reference's soname, and no local symbols left (-s)" \
        "$([ "$(soname "$work/new/scoring/libscoring.so")" = libscoring.so ] && { [ -z "$csfrog" ] || [ "$(soname "$work/ref/scoring/libscoring.so")" = libscoring.so ]; } && [ -z "$(nm "$work/new/scoring/libscoring.so" 2>/dev/null)" ] && echo 1)" \
        "readelf -d $work/new/scoring/libscoring.so"
fi

# ── one check per promise: a library of tests/clib/, a C caller, both frogs ──
# promise <check name> <library> <caller.c> [expected lines...]: both outputs the same, and holding each expected line.
promise() {
    local name=$1 lib=$2 source=$3
    shift 3
    cp "$here/clib/$lib.flet" "$work/$lib.flet"
    # A module the library imports sits beside it: <library>help.flet.
    [ -f "$here/clib/${lib}help.flet" ] && cp "$here/clib/${lib}help.flet" "$work/"
    local which ok=1 why=""
    for which in $sides; do
        if ! build "$which" "$work/$lib.flet" "$work/$which/$lib"; then
            ok=0; why="$which build failed: $work/$which/$lib.log"; continue
        fi
        if ! caller "$which" "$work/$which/$lib" "$here/clib/$source" "$work/$which/$lib.exe"; then
            ok=0; why="$which caller did not compile: $work/$which/$lib.exe.log"; continue
        fi
        (cd "$work/$which" && timeout 60 "./$lib.exe" > "$lib.out" 2>&1)
    done
    if [ $ok = 1 ] && ! cmp -s "$work/ref/$lib.out" "$work/new/$lib.out"; then
        ok=0; why="differs from the reference: diff $work/ref/$lib.out $work/new/$lib.out"
    fi
    for line in "$@"; do
        if [ $ok = 1 ] && ! grep -qF -- "$line" "$work/new/$lib.out"; then
            ok=0; why="no line '$line' in $work/new/$lib.out"
        fi
    done
    check "$name" $ok "$why"
}

promise "status and message: a throw, a runtime error, Result.Err, an overflow, NULL pointers" errors errors.c \
    "divide by zero: status 2, code 'FLET2002'" "throw: status 2, code 'MINE', message 'refused: MINE'" \
    "Result.Err: status 1, code '', message 'empty'" "Result.Ok: status 0" "a NULL runtime: status 3, code 'FLETC1517'"
promise "@symbol names, an overload's suffix, abi_version, a class and its subclass through the upcast" geo geo.c \
    "abi version 2, header 2" "geo_area_of_circle: status 0, 12" "geo_area_float_float: status 0, 6" \
    "a Point where a Point3 is expected: status 3, code 'FLETC1517'"
promise "a String in and out: accents, CJK, an emoji, a NUL, bytes that are not UTF-8" words words.c \
    "not UTF-8: status 3, code 'FLETC1517'" "NULL with a length: status 3"
promise "a list and a map as handles: made, passed back, shared, retained, released" bag bag.c \
    "total: status 0, 30" "total seen through the first: 130" "count a: status 0, 3" \
    "a map where a list is expected: status 3"
promise "the runtime created and destroyed twice in one process; one at a time; a handle outliving it" life life.c \
    "round 2: bump twice: 12" "round 1: a second runtime: status 3, code 'FLETC1517', set: yes" \
    "round 2: a handle of a destroyed runtime: status 3"
promise "top-level code that fails: the runtime holds the error and refuses calls" failing failing.c \
    "create: status 2, set: yes, code 'NOT_READY'" "a call: status 3"

promise "the error path of each kind of call clears its result; empty collections; an enum value outside its variants" \
    edges edges.c \
    "String result: status 2, code 'NO_WORD', message 'no word', result cleared: yes" \
    "record result: status 2, code 'NO_SPOT', message 'no spot', result cleared: yes" \
    "enum result: status 2, code 'NO_COLOUR', message 'no colour', result cleared: yes" \
    "handle result: status 2, code 'NO_LIST', message 'no list', result cleared: yes" \
    "constructor: status 2, code 'NEGATIVE', message 'a box holds no negative value', result cleared: yes" \
    "method: status 2, code 'FLET2002'" "its size: status 0, 0" "a count in it: status 0, 0" \
    "Green's name: status 0, 'green'" "a colour outside the enum: status 3, code 'FLETC1517'"
promise "an export named like a function of an imported module (declared before it) calls the library's own" clash clash.c \
    "score(21): status 0, 42" "viaHelper(21): status 0, 1021"
promise "the same declared after a class method of that name, the imported one declared last: each call its own" clash2 clash2.c \
    "score(5): status 0, 15" "total(5): status 0, 505" "Card_score: status 0, 7"
promise "the memory functions: create_with, stats, collect, trim, on_pressure" mem mem.c \
    "create_with NULL: status 0" "fill: status 0, 1000" "stats: status 0, size kept: yes, allocations counted: yes" \
    "stats of a NULL runtime: status 3"

# refusal <check name> <library> <code>: both frogs refuse the module with the code, in the same words.
refusal() {
    local name=$1 lib=$2 code=$3 which
    cp "$here/clib/$lib.flet" "$work/$lib.flet"
    for which in $sides; do
        build "$which" "$work/$lib.flet" "$work/$which/$lib"
        # The words compared, not the line breaks: the C# frog wraps its messages at the terminal's width. What does cross is
        # left out: the Froglet-written frog's list is longer.
        tr '\n' ' ' < "$work/$which/$lib.log" | tr -s ' ' | grep -o "\[$code\].*" |
            sed 's/which has no C mapping: [^;]*; [^.]*\./which has no C mapping./' > "$work/$which/$lib.refusal"
    done
    check "$name" \
        "$([ -s "$work/new/$lib.refusal" ] && cmp -s "$work/ref/$lib.refusal" "$work/new/$lib.refusal" && [ ! -e "$work/new/$lib/lib$lib.a" ] && echo 1)" \
        "diff $work/ref/$lib.refusal $work/new/$lib.refusal"
}
refusal "an export taking an Any is refused with FLETC1515, in the reference's words" refused FLETC1515
refusal "a wrong @symbol is refused with FLETC1516, in the reference's words" badsymbol FLETC1516

# An export whose parameter has its name, beside an imported module's own function of that name: the module made in memory says which
# one is exported, where its bytecode could not.
cp "$here/clib/clash3.flet" "$here/clib/clashhelp.flet" "$work/"
build new "$work/clash3.flet" "$work/new/clash3" --static
cat > "$work/clash3-main.c" <<'END'
#include "clash3.h"
#include <stdio.h>
int main(void) {
    clash3_runtime *runtime;
    int64_t own = 0, helper = 0;
    if (clash3_runtime_create(&runtime) != CLASH3_OK || clash3_score(runtime, 3, &own) != CLASH3_OK) return 1;
    if (clash3_viaHelper(runtime, 3, &helper) != CLASH3_OK) return 1;
    printf("%d %d\n", (int)own, (int)helper);
    return 0;
}
END
clang -std=c11 -I"$work/new/clash3" "$work/clash3-main.c" "$work/new/clash3/libclash3.a" -lm -lpthread -o "$work/clash3-main" >> "$work/new/clash3.log" 2>&1
check "an export with a parameter of its name, beside an imported function of that name: its own is exported" \
    "$([ "$("$work/clash3-main" 2>&1)" = "12 1003" ] && echo 1)" "$work/new/clash3.log"

# A class member that cannot cross is left out with FLETC1518 and listed in the header; the rest is built.
cp "$here/clib/leftout.flet" "$work/leftout.flet"
build ref "$work/leftout.flet" "$work/ref/leftout" --static
build new "$work/leftout.flet" "$work/new/leftout" --static
check "a member that cannot cross is left out with FLETC1518 and listed in the header, as the reference does" \
    "$([ -f "$work/new/leftout/libleftout.a" ] && grep -q FLETC1518 "$work/new/leftout/leftout.h" && grep -q FLETC1518 "$work/new/leftout.log" && keeps "$work/ref/leftout/leftout.h" "$work/new/leftout/leftout.h" && echo 1)" \
    "missing: $work/new/leftout/leftout.h.missing"

# Two libraries in one process: both static archives linked into one program. (No reference: the C# frog's two archives define the
# same names of the runtime, and a linker refuses them.)
cp "$here/clib/one.flet" "$here/clib/two.flet" "$work/"
pairok=1
build new "$work/one.flet" "$work/new/one" && build new "$work/two.flet" "$work/new/two" || pairok=0
caller new "$work/new/one" "$here/clib/pair.c" "$work/new/pair.exe" "$work/new/two" || pairok=0
(cd "$work/new" && timeout 60 ./pair.exe > pair.out 2>&1)
check "two libraries in one process, linked statically" \
    "$([ $pairok = 1 ] && [ "$(cat "$work/new/pair.out")" = "$(printf 'create: 0 0\none 1003, two 2022\na runtime of the other library: status 3')" ] && echo 1)" \
    "$work/new/pair.out"

# ── the command's options ──
build new "$work/scoring.flet" "$work/new/static-only" --static
check "--static builds the static library only" \
    "$([ -f "$work/new/static-only/libscoring.a" ] && [ ! -e "$work/new/static-only/libscoring.$so" ] && echo 1)" "$work/new/static-only.log"
build new "$work/scoring.flet" "$work/new/shared-only" --shared
check "--shared builds the shared library only" \
    "$([ -f "$work/new/shared-only/libscoring.$so" ] && [ ! -e "$work/new/shared-only/libscoring.a" ] && echo 1)" "$work/new/shared-only.log"
build new "$work/scoring.flet" "$work/new/named" --name jumps --static
check "--name names the header, the library and every symbol" \
    "$([ -f "$work/new/named/jumps.h" ] && [ -f "$work/new/named/libjumps.a" ] && grep -q 'jumps_status jumps_score(jumps_runtime \*runtime' "$work/new/named/jumps.h" && echo 1)" "$work/new/named.log"
build new "$work/scoring.flet" "$work/new/cc" --cc "$(command -v clang)" --static
check "--cc chooses the compiler" "$([ -f "$work/new/cc/libscoring.a" ] && echo 1)" "$work/new/cc.log"
build new "$work/scoring.flet" "$work/new/again" --static
check "two builds of the same module are the same bytes" \
    "$(cmp -s "$work/new/again/libscoring.a" "$work/new/static-only/libscoring.a" && cmp -s "$work/new/again/scoring.h" "$work/new/static-only/scoring.h" && echo 1)"
# The build cache of `frog build` (Cli/BuildCache.flet) leaves --lib out: an unchanged module built again into the same
# folder gives the same files, and a changed exported signature is built again, not served from the last build.
printf '/// Doubles.\nexport fun twice(x: Int): Int {\n    return x * 2;\n}\n' > "$work/sig.flet"
build new "$work/sig.flet" "$work/new/sig" --static
cp "$work/new/sig/sig.h" "$work/new/sig-first.h"
cp "$work/new/sig/libsig.a" "$work/new/sig-first.a"
build new "$work/sig.flet" "$work/new/sig" --static
sameok=$(cmp -s "$work/new/sig/sig.h" "$work/new/sig-first.h" && cmp -s "$work/new/sig/libsig.a" "$work/new/sig-first.a" && echo 1)
printf '/// Doubles.\nexport fun twice(x: Float): Float {\n    return x * 2.0;\n}\n' > "$work/sig.flet"
build new "$work/sig.flet" "$work/new/sig" --static
check "built again into the same folder: unchanged, the same files; a changed signature, a new header and library" \
    "$([ "$sameok" = 1 ] && grep -q 'double x, double \*result' "$work/new/sig/sig.h" && ! cmp -s "$work/new/sig/libsig.a" "$work/new/sig-first.a" && echo 1)" \
    "$work/new/sig.log"
printf 'fun hidden(): Int { return 1; }\n' > "$work/nothing.flet"
build new "$work/nothing.flet" "$work/new/nothing"
check "a module that exports nothing is refused with FLETC1516" \
    "$(grep -q 'FLETC1516' "$work/new/nothing.log" && [ ! -e "$work/new/nothing/libnothing.a" ] && echo 1)" "$work/new/nothing.log"

if [ -n "$write" ]; then
    mkdir -p "$kept/scoring" "$kept/leftout"
    (cd "$work/ref" && cp scoring/scoring.h "$kept/scoring/" && cp leftout/leftout.h "$kept/leftout/" && rm -f python.out rust.out && cp ./*.out ./*.refusal "$kept/")
    echo "written: $(find "$kept" -type f | wc -l | tr -d ' ') files in $kept"
fi
echo "CLibrary.sh: $passed of $total checks pass"
[ "$passed" = "$total" ]
