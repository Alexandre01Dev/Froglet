#!/usr/bin/env bash
# The native toolchain's cache of runtime objects (~/.frog/cache/selfhost-rt): an object built from other runtime
# sources is never linked, and an unchanged runtime is not compiled again.
#
#   bash Tools/FrogCliSelfHost/tests/NativeRtCache.sh <native frog> <work folder>
#
# <work folder> is made if missing; it holds the object cache (USERPROFILE of the builds), a copy of the runtime
# folders whose froglet-rt.c has one more function (froglet_stale_runtime_marker, which writes its name on stderr before
# the program starts: the link leaves out what nothing calls, and a program names none of its own), another copy with one header
# changed by a comment, and the programs built. The repository's runtime is the one beside this script.
# 1. A build from the marked copy fills the cache: its program has the marker (the copy is really used).
# 2. A build from the repository's runtime, with that cache: its program has no marker and runs.
# 3. A second build with nothing changed is answered by the build cache (Cli/BuildCache.flet): "(reused)", the
#    runtime objects' modification times unchanged.
# 4. The program changed (so the build cache misses) and the runtime unchanged: the program is compiled again, the
#    runtime objects are not: "reused 2 of 2 runtime objects", times unchanged. This proves the runtime-object cache
#    on its own. (FROG_NO_CACHE=1 would not do: it turns off the runtime objects' reuse too.)
# 5. A build from the copy whose only change is a comment in a header compiles both runtime objects again.
# 6. FROG_NO_CACHE=1 reuses nothing: the program is compiled and both runtime objects are built again.
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: NativeRtCache.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export USERPROFILE="$work/home"
unset FROG_REPO_ROOT FROG_CWD CCMEL_CWD
cache="$work/home/.frog/cache/selfhost-rt"
rm -f "$cache"/*.o "$cache"/*.key
mkdir -p "$work/home"

copy_runtime() { # <folder>: the two runtime folders of the repository
    mkdir -p "$1/Froglet/Native" "$1/Tools/FletLlvm/runtime"
    cp "$root"/Froglet/Native/*.[ch] "$1/Froglet/Native/"
    cp "$root"/Tools/FletLlvm/runtime/*.[ch] "$1/Tools/FletLlvm/runtime/"
}
copy_runtime "$work/marked"
printf '\nFROGLET_RT_API __attribute__((constructor)) void froglet_stale_runtime_marker(void) { fputs("froglet_stale_runtime_marker\\n", stderr); }\n' >> "$work/marked/Froglet/Native/froglet-rt.c"
copy_runtime "$work/header"
printf '\n/* a comment that changes nothing but the text */\n' >> "$work/header/Froglet/Native/froglet-rt-text.h"
printf 'print("runtime cache ok");\n' > "$work/prog.flet"

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-300)"
    fi
}
build() { # <runtime root> <exe> [entry]: the verbose output in $work/<exe>.log
    (cd "$work" && "$frog" build --native --verbose --runtime "$1" -o "$work/$2" "${3:-prog.flet}") > "$work/$2.log" 2>&1
}
marker() { # <program>: whether it links the marker
    case "$(uname -s)" in
    MINGW* | MSYS* | CYGWIN*)
        # The runtime object that its link (of prog.flet) named, where the names are text.
        obj=$(grep -oh 'froglet-rt-[0-9a-f]*\.o' "$cache"/work_prog-*/fletobj.link 2>/dev/null | head -1)
        LC_ALL=C grep -ac froglet_stale_runtime_marker "$cache/${obj:-none}"; true ;;
    *) "$work/$1" 2>&1 >/dev/null | grep -c froglet_stale_runtime_marker; true ;;
    esac
}
# Every runtime object of the cache (named after their sources, flags and clang: one pair a runtime variant).
times() {
    if [ "$(uname -s)" = Darwin ]; then
        stat -f '%i %m %N' "$cache"/froglet-rt-*.o "$cache"/fletllvm-full-rt-*.o 2>/dev/null
    else
        stat -c '%Y.%y' "$cache"/froglet-rt-*.o "$cache"/fletllvm-full-rt-*.o 2>/dev/null
    fi | tr '\n' ' '
}

build "$work/marked" stale
code=$?
[ "$code" = 0 ] && [ "$(marker stale)" != 0 ]
check "a build from the marked runtime copy has the marker" $? "exit $code: $(tail -3 "$work/stale.log")"

build "$root" current
code=$?
[ "$code" = 0 ] && [ "$(marker current)" = 0 ]
check "with that cache, a build from the repository's runtime does not link the marked objects" $? "exit $code, markers: $(marker current): $(tail -3 "$work/current.log")"
out=$("$work/current" 2>&1)
[ "$out" = "runtime cache ok" ]
check "the program built from the repository's runtime runs" $? "$out"

before=$(times)
sleep 1
build "$root" again
code=$?
after=$(times)
[ "$code" = 0 ] && [ -n "$before" ] && [ "$before" = "$after" ]
check "a second build with nothing changed leaves the runtime objects as they were" $? "exit $code: before $before, after $after"
grep -q '(reused)' "$work/again.log" && ! grep -q 'compiled in' "$work/again.log"
check "a second build with nothing changed is answered by the build cache" $? "$(grep -i 'reused\|compiled in' "$work/again.log")"

printf 'print("runtime cache ok, changed");\n' > "$work/prog2.flet"
build "$root" changed prog2.flet
code=$?
[ "$code" = 0 ] && grep -q 'compiled in' "$work/changed.log" && ! grep -q '(reused)' "$work/changed.log" \
    && [ "$("$work/changed" 2>&1)" = "runtime cache ok, changed" ]
check "a changed program is compiled again and runs" $? "exit $code: $(grep -i 'reused\|compiled in' "$work/changed.log") / $("$work/changed" 2>&1)"
[ "$code" = 0 ] && grep -q 'reused 2 of 2 runtime objects' "$work/changed.log" && [ "$(times)" = "$after" ]
check "the changed program reuses 2 of 2 runtime objects, their times unchanged" $? "$(grep -i 'runtime objects' "$work/changed.log"); before $after, after $(times)"

build "$work/header" header
code=$?
[ "$code" = 0 ] && grep -q 'reused 0 of 2 runtime objects' "$work/header.log" && [ "$(times)" != "$after" ]
check "a comment changed in one header compiles both runtime objects again" $? "exit $code: $(grep -i 'reused' "$work/header.log")"

before=$(times)
sleep 1
FROG_NO_CACHE=1 build "$work/header" nocache
code=$?
[ "$code" = 0 ] && grep -q 'compiled in' "$work/nocache.log" && ! grep -q '(reused)' "$work/nocache.log" \
    && grep -q 'reused 0 of 2 runtime objects' "$work/nocache.log"
check "FROG_NO_CACHE=1 compiles the program and both runtime objects again" $? "exit $code: $(grep -i 'reused\|compiled in' "$work/nocache.log")"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
