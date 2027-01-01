#!/usr/bin/env bash
# PageLoops.sh <frog> <empty work folder>: what an item of a for reads to be made, in a page built as a library. The loops page of
# Examples/Froglet/web_weight/check, whose check.mjs runs it as a web page, driven by a host in C (page_loops/host.c) through the
# same steps: it shows the same.
set -u
[ $# -eq 2 ] || { echo "usage: PageLoops.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "PageLoops.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root USERPROFILE=$work/home
check=$root/Examples/Froglet/web_weight/check
mkdir -p "$work/home"; cp "$check"/pages/loops/* "$here/page_loops/host.c" "$work/"
cd "$work" || exit 1
# Windows has no libm of its own, names a program .exe, and looks for the sanitizers' library on PATH.
libm=-lm; exe=""
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) libm=""; exe=.exe; rt=$("${CC:-clang}" -print-resource-dir)/lib
    PATH="$(cygpath -u "$rt")/windows:$(cygpath -u "$("${CC:-clang}" -print-runtime-dir)"):$PATH" ;; esac
"$frog" build --lib app.fletx --shared -o lib > lib.txt 2>&1 || { cat lib.txt; exit 1; }
${CC:-clang} -O1 lib/src/app.ll lib/src/app_lib.c lib/src/fletllvm-lib.c host.c -Ilib -Ilib/src -DFLETLLVM_PAGE=1 -DFROGLET_STANDALONE=1 \
    -Wno-override-module $libm -fsanitize=address,undefined -fno-sanitize-recover=undefined -o "driven$exe" > driven.txt 2>&1
ASAN_OPTIONS=detect_leaks=0 "./driven$exe" "$(find . -name app.html | head -1)" steps.json > driven.out 2> driven.err
if diff <(sed '/^dump:/,$d' "$check/expected/page-loops.txt" | tr -d '\r') <(tr -d '\r' < driven.out) && ! grep -qE "ERROR: Addr|runtime error" driven.err
then echo "ok    what an item of a for reads to be made, its list follows"
else head -20 driven.txt driven.err; echo "FAIL  what an item of a for reads to be made, its list follows"; exit 1; fi
