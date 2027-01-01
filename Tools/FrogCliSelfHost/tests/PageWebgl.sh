#!/usr/bin/env bash
# std.webgl in a page library (Tools/FletLlvm/runtime/fletllvm-webgl.h): a host in C prints each call and answers it, under
# the address and undefined behaviour sanitizers, and nothing is left at the end.
#
#   Tools/FrogCliSelfHost/tests/PageWebgl.sh <frog> <empty work folder>
set -u
[ $# -ge 2 ] || { echo "usage: PageWebgl.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "PageWebgl.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root USERPROFILE=$work/home
mkdir -p "$work/home"; cp -R "$here"/page_webgl/. "$work/"
cd "$work" || exit 1
bad=0
# Windows has no libm of its own, names a program .exe, and looks for the sanitizers' library on PATH.
libm=-lm; exe=""
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) libm=""; exe=.exe; rt=$("${CC:-clang}" -print-resource-dir)/lib
    PATH="$(cygpath -u "$rt")/windows:$(cygpath -u "$("${CC:-clang}" -print-runtime-dir)"):$PATH" ;; esac
pass() { echo "ok    $1"; }
fail() { bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -30 "$2"; }

"$frog" build --lib page.flet --shared -o lib > lib.txt 2>&1
if [ -s lib/page.h ] && ! grep -q FLETC1502 lib.txt; then pass "a page that asks std.webgl is built with no warning"; else fail "a page that asks std.webgl is built with no warning" lib.txt; fi
${CC:-clang} -O1 lib/src/page.ll lib/src/page_lib.c lib/src/fletllvm-lib.c host.c -Ilib -Ilib/src -DFLETLLVM_PAGE=1 -DFROGLET_STANDALONE=1 \
    -DFROGLET_TRACK_ALLOCATIONS -Wno-override-module $libm -fsanitize=address,undefined -fno-sanitize-recover=undefined -o "driven$exe" > driven.txt 2>&1
FROGLET_LEAK_REPORT=1 "./driven$exe" > driven.out 2> driven.err
if [ -s driven.out ] && diff <(tr -d '\r' < expected.txt) <(tr -d '\r' < driven.out) > driven.diff && ! grep -qE "ERROR|runtime error|leak" driven.err; then pass "a host answers each call, and nothing is left"
else fail "a host answers each call, and nothing is left" driven.diff; head -20 driven.txt driven.err; fi
[ "$bad" = 0 ]
