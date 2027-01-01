#!/usr/bin/env bash
# Native programs that call functions of C libraries (`extern`): the self-hosted frog's `frog build --native`,
# `frog run` and `frog test`, on Linux and macOS.
#
#   Tools/FrogCliSelfHost/tests/Extern.sh <frog> <work folder>
#
# A small C library (extern/shapes.c), compiled here with $CC (else clang), has every shape an extern declares;
# extern/shapes.flet calls them and prints what the virtual machine of the C# frog printed for it (below), errors of a
# missing library, symbol or release function included, and extern/contracts.flet gives them arguments that are not of
# their type. extern/libc.flet calls functions of the C library that are declared with `...` in C, reads errno, and
# calls externs from two workers. Then: errno lasts through what the runtime does between two calls, a project calls the
# libraries its project.pad consents to and no other, the units and their shares give the same IR, a changed extern is
# compiled again and an unchanged one is not, `frog test` calls externs, a bytecode file and a web page still refuse
# them (CCMEL04), and the sources of a C library compile by themselves.
#
# Exit 0 when every check passes.
set -u
frog=${1:?usage: Extern.sh <frog> <work folder>}
work=${2:?usage: Extern.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}" NO_COLOR=1
unset FROG_NO_CACHE NO_SUCH_VARIABLE_HERE
cc=${CC:-clang}
case "$(uname -s)" in Darwin) library=.dylib ;; *) library=.so ;; esac
total=0
passed=0
check() { # <label> <expected text> <actual text>
    total=$((total + 1))
    # A program that `frog run` starts also looks for a library in its own folder, in frog's cache.
    set -- "$1" "$2" "$(printf '%s\n' "$3" | sed -E "s#'[^']*/\.frog/[^']*', ##g")"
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
    tried="'$work/libnolibrary.dylib', '$work/nolibrary.dylib', '$work/libnolibrary.so', '/usr/lib/libnolibrary.dylib', '/opt/homebrew/lib/libnolibrary.dylib', '/usr/local/lib/libnolibrary.dylib'"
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
[90, 75, 89, 89] [42, 2, 3, 46] [1, 3, 6, 10]
-5000000000 6000000001 5000000000
1 2 4096 8390656 -5000000000 6000000000
-2 1 true 255 3 0.2 -1 -1
big ref: FLET2003 Extern function 'big_u64' wrote $range
big result: FLET2003 Extern function 'give_u64' returned $range
5
1 -2 [9, 9, 3]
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
Door(7, false) closed Gate(1.5, 1.5, 1.5, false) 0
Door(7, true) open Gate(1.5, 1.5, 1.5, true) 1
Door(7, true) open Gate(1.5, 1.5, 1.5, true) 1
Door(7, true) open Gate(1.5, 1.5, 1.5, true) 1
Door(7, true) open Gate(1.5, 1.5, 1.5, true) 1
symbol: FLET3103 Extern function 'missing': Native library 'shapes' does not export a symbol named 'missing'.
library: FLET3102 Extern function 'absent': Native library 'nolibrary' could not be loaded: tried $tried.
release: FLET3103 Extern function 'strdup' releases its result with 'no_such_free': Native library 'c' does not export a symbol named 'no_such_free'.
-1 33"
check "every shape of extern, frog run" "note: some objects of this program may point at each other in a loop (List in lists and 15 other places). The program is right as it is: Froglet finds such loops while it runs, and frees them. To hide this note: --gc-warning off, or gc-warning = off in project.pad.
$expected" "$("$frog" run shapes.flet 2>&1)"
# FROG_CHECK_KINDS: each value is checked against what the emitter takes it for, an extern's result among them.
FROG_CHECK_KINDS=1 "$frog" build --native --chunks 2 -o "$work/shapes-units" shapes.flet > units.log 2>&1 || cat units.log
check "every shape of extern, in many units, every kind checked" "$expected" "$("$work/shapes-units" 2>&1)"

not_a() { # <type> <the given value's> <parameter>
    echo "FLET2005 Parameter '$3' expects '$1', but received '$2'."
}
single="FLET2005 Expected a value of type 'Float32', found 'Float'."
expected="Int8 200: $(not_a Int8 Int a)
Int32 10000000000: $(not_a Int32 Int b)
UInt16 -1: $(not_a UInt16 Int a)
UInt64 -1: $(not_a UInt64 Int b)
Float32 1e200: $(not_a Float32 Float a)
Float32 infinite: Infinity
Float 1e200: true
before the library: $(not_a Byte Int x)
a library: FLET3102 Extern function 'absent': Native library 'nolibrary' could not be loaded: tried $tried.
port for a UInt16: $(not_a UInt16 String a)
size for a UInt16: $(not_a UInt16 Int a)
ratio for a UInt16: $(not_a UInt16 Float a)
one for a UInt16: $(not_a UInt16 One a)
on for a UInt16: $(not_a UInt16 Bool a)
names for a UInt16: $(not_a UInt16 List a)
room for a UInt16: $(not_a UInt16 Room a)
more for a UInt16: $(not_a UInt16 Map a)
call for a UInt16: $(not_a UInt16 Function a)
a number for a Bool: $(not_a Bool Int a)
a number for a String: $(not_a String Int text)
a number for a String?: $(not_a 'String?' Int text)
a String for a Pointer?: $(not_a 'Pointer?' String at)
a Map for a List: $(not_a 'List<Int32>' Map items)
Strings in a List of numbers: FLET2005 Extern function 'sum_i32' was given a 'List<Int32>' whose element 0 is a, outside its C type.
a record of one field for three: $(not_a Vector One v)
a record: Vector(2, 4, 6)
an Int for a Float: 35000
no ref: FLET2007 Parameter 'a' requires a ref argument.
a Float32 field: $single
a Float32 field, with: $single
a Float32 field that fits: Single(0.5, 3)
a Float32: $single
a Float32, infinite: Infinity
a Float32 by its test: false true true
a Float32 by its cast: FLET2012 Cannot cast a 'Float' to 'Float32'.
own 1 true
NULL left in a ref: FLET3105 Extern function 'two_out' left NULL in a 'ref Pointer'; declare it 'ref Pointer?' if the library may write none.
own 1
NULL returned: FLET3105 Extern function 'none_out' returned NULL where it promises a String; declare 'String?' if the library may return none."
check "an argument that is not of its parameter's type is refused" "note: some objects of this program may point at each other in a loop (closure in numbers and 27 other places). The program is right as it is: Froglet finds such loops while it runs, and frees them. To hide this note: --gc-warning off, or gc-warning = off in project.pad.
$expected" "$("$frog" run contracts.flet 2>&1)"

expected="opened true mode 416
missing -1 true
flags true
closed twice -1 true
pipe 0 5
ioctl 0 5
read 5 hello...........
snprintf 20 -7 2.50 héé -8 0.5
FROM A WORKER and FROM ANOTHER 5"
check "the C library: variadic functions, errno, workers" "note: some objects of this program may point at each other in a loop (List in main and 4 other places). The program is right as it is: Froglet finds such loops while it runs, and frees them. To hide this note: --gc-warning off, or gc-warning = off in project.pad.
$expected" "$("$frog" run libc.flet 2>&1)"
says "the units give the same IR as their shares" "units give the same IR as their shares" \
    "$(FROG_CHECK_NATIVE_MODULE=1 FROG_NO_CACHE=1 "$frog" build --native --chunks 2 -o "$work/libc-units" libc.flet 2>&1)"

if [ "$library" = .dylib ]; then
    # Two that macOS alone declares, or is asked for by its file.
    cat > macos.flet <<'END'
extern "c" fun snprintf_l(ref text: List<UInt8>, size: UInt64, place: Pointer?, format: String, a: Int32, b: Float): Int32
extern "/usr/lib/libSystem.B.dylib" fun sprintf(ref text: List<UInt8>, format: String, a: Int32, b: Float): Int32

List<UInt8> text = [];
text.resize(64, 0);
Int32 size = snprintf_l(ref text, 64, null, "%d %.2f", 41, 2.5);
print(fromUtf8(text[:size]));
size = sprintf(ref text, "%d %.1f", -7, 0.5);
print(fromUtf8(text[:size]));
END
    check "macOS's own variadic functions" "note: some objects of this program may point at each other in a loop (List in top level). The program is right as it is: Froglet finds such loops while it runs, and frees them. To hide this note: --gc-warning off, or gc-warning = off in project.pad.
41 2.50
-7 0.5" "$("$frog" run macos.flet 2>&1)"
fi

# A library looked for in vain, then another found, between close and the extern that reads the errno it left.
cat > errno.flet <<'END'
extern "c" fun close(fd: Int32): Int32
extern "nolibrary" fun absent(): Int32
extern "shapes" fun my_errno(): Pointer
extern "shapes" fun int_at(at: Pointer): Int32

Int32 closed = close(-1);
var code = "";
try { absent(); } catch (e: Error) { code = e.code; }
Int32 left = int_at(my_errno());
print(closed, code, left);
END
check "errno lasts through what the runtime does" "-1 FLET3102 9" "$("$frog" run errno.flet 2>&1)"

# Native code is the project's to allow (FROGLET_SPEC.md §14.6.4).
project() { # <folder> <lines of its project.pad>
    mkdir -p "$1"
    printf 'project %s {\n    include std\n%b}\n' "$1" "$2" > "$1/project.pad"
    printf 'extern "c" fun getpid(): Int32\nextern "c" {\n    fun abs(x: Int32): Int32\n}\nprint("native code ran:", getpid() > 0, abs(-3));\n' > "$1/main.flet"
}
refused() { # <label> <folder> <the error>
    says "$1: refused by run" "$3" "$("$frog" run "$2/main.flet" 2>&1)"
    says "$1: refused by check" "$3" "$("$frog" check --no-fix "$2/main.flet" 2>&1)"
}
project unlisted ""
refused "a library project.pad does not list" unlisted "error FLET1851: Native library 'c' is not authorized by project.pad; add the line 'native c' to allow it."
project other "    native m, sqlite3\n    // native c\n"
refused "a library beside those it lists" other "error FLET1851: Native library 'c' is not authorized by project.pad"
project banned "    native c\n    forbid net, ffi\n"
refused "a project that forbids native code" banned "error FLET1739: This project declares native code (extern \"c\" fun getpid), but the project forbids it (line 4 of project.pad ('forbid net, ffi'))"
project undeclared "    native c\n    capabilities fs\n"
refused "a project whose capabilities leave it out" undeclared "error FLET1736: Package 'undeclared' reaches native code (extern \"c\" fun getpid), which needs the 'ffi' capability"
project listed "    native m, c\n    native sqlite3 {\n        win-x64 = \"libs/sqlite3.dll\"\n    }\n    capabilities fs, \"ffi?\"\n    forbid net\n"
check "a project that lists the library" "native code ran: true 3" "$("$frog" run listed/main.flet 2>&1)"
mkdir -p lines
printf 'include std\nnative c   # the C library\nnative sqlite3 win-x64 libs/sqlite3.dll\nforbid net   # not ffi\n' > lines/project.pad
cp listed/main.flet lines/main.flet
check "a project.pad in the line format" "warning FLET1523
native code ran: true 3" "$("$frog" run lines/main.flet 2>&1 | sed 's/^\(warning FLET1523\): .*/\1/')"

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
error FLET3102: Extern function 'absent': Native library 'nolibrary' could not be loaded: tried $tried.
  --> lazy.flet:1:47
  |
1 | extern \"nolibrary\" fun absent(x: Int32): Int32
  |                                               ^
error: Runtime error
2" "$out
$code"

# The object of the externs' C file follows the externs, and nothing else. (--clang: its files are counted.)
program() { # <C symbol> <added to its result>
    printf 'extern "shapes" fun op(a: Int32, b: Int32): Int32 as "%s"\nextern "shapes" fun add_i64(a: Int, b: Int): Int\nprint(op(40, 2) + %s, add_i64(1, 2));\n' "$1" "$2" > changed.flet
    "$frog" build --native --clang --verbose -o "$work/changed" changed.flet > changed.log 2>&1 || cat changed.log
    printf '%s %s' "$("$work/changed" 2>&1)" "$(grep -o '[0-9]* files compiled by clang' changed.log)"
}
check "a first build compiles the unit and the externs" "42 3 2 files compiled by clang" "$(program add_i32 0)"
check "a change of the program compiles the unit only" "43 3 1 files compiled by clang" "$(program add_i32 1)"
check "another symbol compiles both again" "39 3 2 files compiled by clang" "$(program sub_i32 1)"

cat > calls_test.flet <<'END'
extern "shapes" fun add_i32(a: Int32, b: Int32): Int32

assert(add_i32(40, 2) == 42);
END
says "frog test calls externs" "1 test passed" "$("$frog" test calls_test.flet 2>&1)"

cat > session.flet <<'END'
class Session {
    var names: PersistentMap<String, Int>
}
Session s = Session();
print(s.names);
END
check "a field that starts as an empty PersistentMap" "note: some objects of this program may point at each other in a loop (Session in top level). The program is right as it is: Froglet finds such loops while it runs, and frees them. To hide this note: --gc-warning off, or gc-warning = off in project.pad.
PersistentMap{}" "$("$frog" run session.flet 2>&1)"

# Where a program looks for its libraries: beside it once it has moved, never in the folder it is started from.
mkdir -p "$work/made" "$work/moved" "$work/elsewhere"
printf 'int answer(void) { return 42; }\n' > made/deep.c
"$cc" -shared -fPIC -o "$work/made/libdeep$library" made/deep.c
printf 'extern "deep" fun answer(): Int32;\ntry {\n    print(answer());\n} catch (e: Error) {\n    print(e.code);\n}\n' > made/main.flet
"$frog" build --native -o "$work/made/program" made/main.flet > made.log 2>&1 || cat made.log
mv "$work/made/program" "$work/made/libdeep$library" "$work/moved/"
check "a program and its library moved together" "42" "$(cd "$work/elsewhere" && "$work/moved/program" 2>&1)"
mv "$work/moved/libdeep$library" "$work/elsewhere/"
check "a library in the current folder is not loaded" "FLET3102" "$(cd "$work/elsewhere" && "$work/moved/program" 2>&1)"

says "a bytecode file refuses externs" "CCMEL04" "$("$frog" build --bytecode -o "$work/lazy.fletbc" lazy.flet 2>&1)"
mkdir -p given/native; cp "$work/made/libdeep$library" given/native/ 2>/dev/null || cp "$work/moved/libdeep$library" given/native/ 2>/dev/null || cp "$work/elsewhere/libdeep$library" given/native/
printf 'project given {\n    include std\n    native deep { osx-arm64 = "native/libdeep%s", linux-x64 = "native/libdeep%s", linux-arm64 = "native/libdeep%s" }\n}\n' "$library" "$library" "$library" > given/project.pad
printf 'extern "deep" fun answer(): Int32;\nexport fun depth(): Int {\n    return Int(answer());\n}\n' > given/given.flet
says "a C library refuses a file of the project" "CCMEL04" "$("$frog" build --lib --shared -o "$work/given-lib" given/given.flet 2>&1)"
says "a web page refuses externs" "CCMEL04" "$("$frog" build --target web -o "$work/web" lazy.flet 2>&1)"

# frog build --lib leaves the library's sources, to build it on another system (Docs/froglet/c-abi.md).
printf 'export fun twice(a: Int): Int {\n    return a * 2;\n}\n' > twice.flet
"$frog" build --lib --shared -o "$work/lib" twice.flet > lib.log 2>&1 || cat lib.log
compiled=""
for source in fletllvm-lib.c twice_lib.c; do
    (cd lib/src && "$cc" -std=c11 -O0 -DFROGLET_STANDALONE=1 -I. -c "$source" -o "$work/again.o") 2> again.log &&
        compiled="$compiled $source"
done
check "the sources of a C library compile by themselves" " fletllvm-lib.c twice_lib.c" "$compiled"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
