#!/usr/bin/env bash
# The build cache of the frog written in Froglet (Cli/BuildCache.flet, Host/InputLog.flet): a build whose inputs are
# all unchanged gives the last build's program or bytecode without compiling; any change of a file the build read, of
# the compiler, of the runtime or of the arguments builds again; and what a build through the cache gives is what a
# cold build of the same sources gives, byte for byte.
#
#   bash Tools/FrogCliSelfHost/tests/BuildCache.sh <native frog> <work folder>
#
# <native frog>: a frog built from this tree (Tools/FrogCliSelfHost/selfcompile.sh). <work folder> is made if missing;
# it holds the project, its object and build caches (USERPROFILE of the builds) and the programs. A project of three
# files: main.flet imports Lib/Greeting.flet, which imports Lib/Words.flet. The checks, in order:
#  1-3. A first build, then the same build again: "(reused)", no compilation, the same program, and it runs.
#  4-6. A message of main.flet changed: built again, the new message printed, the program byte for byte the one a
#       cold build (FROG_NO_CACHE=1, empty caches) of the same sources makes; the same for the bytecode.
#  7-8. The exported signature of Lib/Greeting.flet changed so that main.flet no longer compiles: the error names
#       main.flet and no program is given back, also on a second try.
#  9-10. The change undone: the build is the one before it again (reused), and it prints the message of step 4.
#  11. A file of the project's folder that nothing reads, added: still reused.
#  12. Lib/Words.flet, two imports away, changed: built again, its new word printed.
#  13. FROG_NO_CACHE=1: built again although nothing changed.
#  14. Another frog whose program differs (by one byte; on a Mac, by its signature): built again (the compiler's identity is its content; on
#      Windows, the stamp of its sources: reused).
#  15. A copy of the same frog at another path: reused (the identity is the content, not the path).
#  16. The runtime (FROG_REPO_ROOT) unchanged: reused; one of its headers changed by a comment: built again.
#  17-18. build --bytecode twice: the second reused, and equal to a cold build's bytecode.
# Also copy the first cached program into a new nested output folder.
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: BuildCache.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
. "$here/same_program.sh"
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
unset FROG_CWD CCMEL_CWD FROG_NO_CACHE
rm -rf "$work/home" "$work/project" "$work/cold" "$work/out"
mkdir -p "$work/home" "$work/project/Lib" "$work/out"
p=$work/project

pass=0
total=0
check() { # <name> <command...>
    total=$((total + 1))
    if "${@:2}"; then
        pass=$((pass + 1))
        echo "ok   $1"
    else
        echo "FAIL $1"
    fi
}
has() { grep -qF -- "$2" "$1"; }
lacks() { ! grep -qF -- "$2" "$1"; }

write_words() { printf 'export fun word(): String {\n    return "%s";\n}\n' "$1" > "$p/Lib/Words.flet"; }
write_greeting() { # <signature: plain or named>
    if [ "$1" = plain ]; then
        printf 'import Lib.Words.{word};\nexport fun greeting(): String {\n    return "hello " + word();\n}\n' > "$p/Lib/Greeting.flet"
    else
        printf 'import Lib.Words.{word};\nexport fun greeting(name: String): String {\n    return "hello " + name + " " + word();\n}\n' > "$p/Lib/Greeting.flet"
    fi
}
write_main() { printf 'import Lib.Greeting.{greeting};\nfun main(): Int {\n    print("%s: " + greeting());\n    return 0;\n}\n' "$1" > "$p/main.flet"; }

build() { # <log> [frog] [more arguments]: a native build of the project into out/prog
    local log=$1 f=${2:-$frog}
    shift 2 2>/dev/null || shift $#
    "$f" build --native --verbose --entry main -o "$work/out/prog" "$p/main.flet" "$@" > "$work/$log" 2>&1
}
cold() { # <name>: a cold build (no cache, an empty home) of the project as it is, native and bytecode. The program is
    # named as the other builds name it: a Mac's linker signs it with that name.
    rm -rf "$work/cold"
    mkdir -p "$work/cold/home" "$work/cold/$1"
    USERPROFILE="$work/cold/home" FROG_NO_CACHE=1 "$frog" build --native --entry main -o "$work/cold/$1/prog" "$p/main.flet" > "$work/cold-$1.log" 2>&1
    USERPROFILE="$work/cold/home" FROG_NO_CACHE=1 "$frog" build --bytecode --entry main -o "$work/cold/$1.fletbc" "$p/main.flet" >> "$work/cold-$1.log" 2>&1
}

write_words "frog"
write_greeting plain
write_main "first"
# A diagnostic pass need not assemble debugger tables. Its saved function
# bodies must still supply all debug records to a later bytecode build.
check_then_build() {
    "$frog" check --bytecode --no-fix "$p/main.flet" > "$work/check.log" 2>&1 &&
        "$frog" build --bytecode --verbose --entry main -o "$work/out/from-check.fletbc" "$p/main.flet" > "$work/from-check.log" 2>&1 &&
        grep -Eq 'bodies replayed for [1-9][0-9]* modules' "$work/from-check.log" &&
        "$frog" build --bytecode --no-cache --entry main -o "$work/out/full.fletbc" "$p/main.flet" > "$work/full.log" 2>&1 &&
        cmp -s "$work/out/from-check.fletbc" "$work/out/full.fletbc"
}
check "bodies saved by check reproduce a cold build's complete bytecode" check_then_build
build b1.log
build b2.log
check "a second build with nothing changed is reused" has "$work/b2.log" "(reused)"
check "a reused build compiles nothing" lacks "$work/b2.log" "compiled in"
check "the reused program runs" bash -c "'$work/out/prog' | grep -qx 'first: hello frog'"
new_output() {
    local other="$work/out/new folder/again/prog"
    "$frog" build --native --verbose --entry main -o "$other" "$p/main.flet" > "$work/other.log" 2>&1 &&
        has "$work/other.log" "(reused)" && lacks "$work/other.log" ".copying" &&
        cmp -s "$work/out/prog" "$other"
}
check "a cache hit creates a new output folder before copying" new_output

write_main "second"
build b3.log
check "a changed message builds again" lacks "$work/b3.log" "(reused)"
cp "$work/out/prog" "$work/out/prog-second"
"$frog" build --bytecode --entry main -o "$work/out/second.fletbc" "$p/main.flet" > "$work/b3bc.log" 2>&1
cold second
check "the new message is printed" bash -c "'$work/out/prog' | grep -qx 'second: hello frog'"
of_a_cold_build() { same_program "$work/out/prog-second" "$work/cold/second/prog" && cmp -s "$work/out/second.fletbc" "$work/cold/second.fletbc"; }
check "the program is byte for byte a cold build's, and so is the bytecode" of_a_cold_build

write_greeting named
build b4.log; code4=$?
check "a signature change that breaks main.flet is an error there" \
    bash -c "[ $code4 -ne 0 ] && grep -q 'main.flet' '$work/b4.log' && ! grep -qF '(reused)' '$work/b4.log'"
build b5.log; code5=$?
check "the error stays on a second try" bash -c "[ $code5 -ne 0 ] && grep -q 'main.flet' '$work/b5.log'"

write_greeting plain
build b6.log
check "the change undone, the build is reused" has "$work/b6.log" "(reused)"
check "and it is the program of the second message" bash -c "cmp -s '$work/out/prog' '$work/out/prog-second' && '$work/out/prog' | grep -qx 'second: hello frog'"

printf 'nobody reads this\n' > "$p/notes.txt"
build b7.log
check "a file nothing reads changes nothing" has "$work/b7.log" "(reused)"

write_words "toad"
build b8.log
check "a change two imports away builds again" bash -c "! grep -qF '(reused)' '$work/b8.log' && '$work/out/prog' | grep -qx 'second: hello toad'"

FROG_NO_CACHE=1 build b9.log
check "FROG_NO_CACHE=1 builds again" bash -c "! grep -qF '(reused)' '$work/b9.log' && grep -q 'compiled in' '$work/b9.log'"

cp "$frog" "$work/frog-other"
case "$(uname -s)" in
    # A Mac knows a program by the hash of its signature, which covers all of its pages and its identifier.
    Darwin) codesign --force --sign - --identifier frog.other "$work/frog-other" 2> /dev/null ;;
    *) printf '\0' >> "$work/frog-other" ;;
esac
build b10.log "$work/frog-other"
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*)
        # On Windows the identity is the stamp of the frog's sources (Cli/BuildStamp.flet, no /proc to find the
        # executable): a byte appended to the program changes no source.
        check "on Windows, a compiler of the same sources is reused" has "$work/b10.log" "(reused)" ;;
    *)
        check "a compiler whose program differs builds again" lacks "$work/b10.log" "(reused)" ;;
esac

build b10b.log
cp "$frog" "$work/frog-copy"
build b11.log "$work/frog-copy"
check "the same compiler at another path is reused" has "$work/b11.log" "(reused)"

mkdir -p "$work/rt/Froglet/Native" "$work/rt/Tools/FletLlvm/runtime"
cp "$root"/Froglet/Native/*.[ch] "$work/rt/Froglet/Native/"
cp "$root"/Tools/FletLlvm/runtime/*.[ch] "$work/rt/Tools/FletLlvm/runtime/"
FROG_REPO_ROOT="$work/rt" build b12.log
FROG_REPO_ROOT="$work/rt" build b13.log
printf '\n/* a comment */\n' >> "$work/rt/Froglet/Native/froglet-rt-text.h"
FROG_REPO_ROOT="$work/rt" build b14.log
check "a runtime header changed by a comment builds again" \
    bash -c "grep -qF '(reused)' '$work/b13.log' && ! grep -qF '(reused)' '$work/b14.log'"

"$frog" build --bytecode --entry main -o "$work/out/a.fletbc" "$p/main.flet" > "$work/b15.log" 2>&1
"$frog" build --bytecode --entry main -o "$work/out/a.fletbc" "$p/main.flet" > "$work/b16.log" 2>&1
cold toad
check "a second bytecode build is reused" has "$work/b16.log" "(reused)"
check "and it is a cold build's bytecode" cmp -s "$work/out/a.fletbc" "$work/cold/toad.fletbc"

no_cache_twice() {
    for i in 1 2; do
        "$frog" build --no-cache --verbose --bytecode --entry main -o "$work/out/forced.fletbc" "$p/main.flet" > "$work/forced-$i.log" 2>&1 || return 1
        has "$work/forced-$i.log" "bytecode written in" &&
            lacks "$work/forced-$i.log" "bodies replayed" &&
            lacks "$work/forced-$i.log" "(reused)" &&
            cmp -s "$work/out/forced.fletbc" "$work/cold/toad.fletbc" || return 1
    done
    "$frog" build --bytecode --entry main -o "$work/out/a.fletbc" "$p/main.flet" > "$work/after-cold.log" 2>&1 &&
        has "$work/after-cold.log" "(reused)"
}
check "--no-cache always recompiles and leaves the previous artifact intact" no_cache_twice

echo "$pass of $total checks pass"
[ "$pass" -eq "$total" ] || exit 1
