#!/usr/bin/env bash
# Native programs that call functions of C libraries (`extern`): the self-hosted frog's `frog build --native`,
# `frog run` and `frog test`, on Linux and macOS.
#
#   Tools/FrogCliSelfHost/tests/Extern.sh <frog> <work folder>
#
# A small C library (extern/shapes.c), compiled here with $CC (else clang), has every shape an extern declares;
# extern/shapes.flet calls them and prints what the virtual machine of the C# frog printed for it (below), errors of a
# missing library, symbol or release function included. extern/libc.flet calls functions of the C library that are
# declared with `...` in C, reads errno, and calls externs from two workers. Then: the units and their shares give the
# same IR, a changed extern is compiled again and an unchanged one is not, `frog test` calls externs, and a bytecode
# file and a web page still refuse them (CCMEL04).
#
# Exit 0 when every check passes.
set -u
frog=${1:?usage: Extern.sh <frog> <work folder>}
work=${2:?usage: Extern.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}"
unset FROG_NO_CACHE NO_SUCH_VARIABLE_HERE
cc=${CC:-clang}
case "$(uname -s)" in Darwin) library=.dylib ;; *) library=.so ;; esac
total=0
passed=0
check() { # <label> <expected text> <actual text>
    total=$((total + 1))
    if [ "$2" = "$3" ]; then
        passed=$((passed + 1))
        echo "ok   $1"
    else
        echo "FAIL $1"
        diff <(printf '%s\n' "$2") <(printf '%s\n' "$3") | head -12
    fi
}
says() { # <label> <text its output must hold> <actual text>
    case "$3" in
        *"$2"*) check "$1" same same ;;
        *) check "$1" "...$2..." "$3" ;;
    esac
}

cp "$root"/Tools/FrogCliSelfHost/tests/extern/*.flet "$work/"
"$cc" -O1 -fPIC -shared -o "$work/libshapes$library" "$root/Tools/FrogCliSelfHost/tests/extern/shapes.c" || {
    echo "Extern.sh: $cc cannot compile the test's library" >&2
    exit 1
}
cd "$work" || exit 1

if [ "$library" = .dylib ]; then
    tried="'$work/libnolibrary.dylib', '$work/nolibrary.dylib', '$work/libnolibrary.so', 'libnolibrary.dylib', 'nolibrary.dylib', 'libnolibrary.so'"
else
    tried="'$work/libnolibrary.so', '$work/nolibrary.so', 'libnolibrary.so', 'nolibrary.so'"
fi
range="a value outside the supported range: A UInt64 result above Int64.MaxValue cannot be held by a dynamic value."
bad=$(printf 'bad \357\277\275 byte')
expected="-120 -32000 -2000000005 -9000000001
250 65000 4000000005 9000000001
-56 44 -5536 54464
2.5 2.75 false true false
65787
1120120
299999 0 3.75
[2, -4, 600] [false, true, false] [250, 250, 250, 250, 1, 1] 251
255 -1
count: FLET2005 Extern function 'short_count' was given a 'List<UInt8>' of 256 elements, more than its count, a 'uint8_t', can hold.
big list: FLET2003 Extern function 'big_list' returned $range
-2 1 true 255 3 0.2 -1 -1
big ref: FLET2003 Extern function 'big_u64' wrote $range
big result: FLET2003 Extern function 'give_u64' returned $range
5
42 -1
null pointer: FLET3105 Extern function 'open_box' returned NULL where it promises a Pointer; declare 'Pointer?' if the library may return none.
1 true 7
1 true
héllo none $bad
5 0 -1
xxxxx none 0 0
zero: FLET2005 Extern function 'text_size' was given a String containing U+0000, which a C string cannot hold; pass the bytes as a List<UInt8> instead.
null text: FLET3105 Extern function 'getenv' returned NULL where it promises a String; declare 'String?' if the library may return none.
-2 1 Small(-2, 1)
2 5 -6
127 3.5 1 false 1
symbol: FLET3103 Extern function 'missing': Native library 'shapes' does not export a symbol named 'missing'.
library: FLET3102 Extern function 'absent': Native library 'nolibrary' could not be loaded: tried $tried.
release: FLET3103 Extern function 'strdup' releases its result with 'no_such_free': Native library 'c' does not export a symbol named 'no_such_free'.
-1 33"
check "every shape of extern, frog run" "$expected" "$("$frog" run shapes.flet 2>&1)"
# FROG_CHECK_KINDS: each value is checked against what the emitter takes it for, an extern's result among them.
FROG_CHECK_KINDS=1 "$frog" build --native --chunks 2 -o "$work/shapes-units" shapes.flet > units.log 2>&1 || cat units.log
check "every shape of extern, in many units, every kind checked" "$expected" "$("$work/shapes-units" 2>&1)"

expected="opened true mode 416
missing -1 true
flags true
closed twice -1 true
pipe 0 5
ioctl 0 5
read 5 hello...........
snprintf 20 -7 2.50 héé -8 0.5
FROM A WORKER and FROM ANOTHER 5"
check "the C library: variadic functions, errno, workers" "$expected" "$("$frog" run libc.flet 2>&1)"
says "the units give the same IR as their shares" "units give the same IR as their shares" \
    "$(FROG_CHECK_NATIVE_MODULE=1 FROG_NO_CACHE=1 "$frog" build --native --chunks 2 -o "$work/libc-units" libc.flet 2>&1)"

# A program is linked and starts without the library of a function it does not call; an error nobody catches ends it.
cat > lazy.flet <<'END'
extern "nolibrary" fun absent(x: Int32): Int32
extern "c" fun abs(x: Int32): Int32

print(abs(-4));
absent(1);
END
out=$("$frog" run lazy.flet 2>&1)
code=$?
check "an error of an extern that nobody catches: exit 2" "4
FLET3102: Extern function 'absent': Native library 'nolibrary' could not be loaded: tried $tried.
2" "$out
$code"

# The object of the externs' C file follows the externs, and nothing else.
program() { # <C symbol> <added to its result>
    printf 'extern "shapes" fun op(a: Int32, b: Int32): Int32 as "%s"\nextern "shapes" fun add_i64(a: Int, b: Int): Int\nprint(op(40, 2) + %s, add_i64(1, 2));\n' "$1" "$2" > changed.flet
    "$frog" build --native --verbose -o "$work/changed" changed.flet > changed.log 2>&1 || cat changed.log
    printf '%s %s' "$("$work/changed" 2>&1)" "$(grep -o '[0-9]* files compiled by clang' changed.log)"
}
check "a first build compiles the unit and the externs" "42 3 2 files compiled by clang" "$(program add_i32 0)"
check "a change of the program compiles the unit only" "43 3 1 files compiled by clang" "$(program add_i32 1)"
check "another symbol compiles both again" "39 3 2 files compiled by clang" "$(program sub_i32 1)"

cat > calls_test.flet <<'END'
extern "shapes" fun add_i32(a: Int32, b: Int32): Int32

assert(add_i32(40, 2) == 42);
END
says "frog test calls externs" "PASS calls_test" "$("$frog" test calls_test.flet 2>&1)"

says "a bytecode file refuses externs" "CCMEL04" "$("$frog" build --bytecode -o "$work/lazy.fletbc" lazy.flet 2>&1)"
says "a web page refuses externs" "CCMEL04" "$("$frog" build --target web -o "$work/web" lazy.flet 2>&1)"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
