#!/usr/bin/env bash
# PageAwaits.sh <frog> <work folder>: `await` and sleep() in a page built as a C library (frog build --lib of a file that asks
# std.dom; Docs/froglet/c-abi.md, "Pages"). What is ready goes on after each call of the host, what waits for a time asks
# the host for a timer, and nothing ever holds the host. page_awaits/host.c has the loop, page_awaits/expected.txt what it prints.
set -u
[ $# -eq 2 ] || { echo "usage: PageAwaits.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd -P)
here=$(cd "$(dirname "$0")" && pwd)
export FROG_REPO_ROOT=${FROG_REPO_ROOT:-$(cd "$here/../../.." && pwd)} USERPROFILE=${USERPROFILE:-$work/home}
cp "$here"/page_awaits/* "$work/"
cd "$work" || exit 1
"$frog" build --lib page.flet --shared -o lib > lib.txt 2>&1 || { cat lib.txt; exit 1; }
# The sources it leaves, with the cells counted and the checkers of memory and of what C leaves undefined.
${CC:-clang} -O1 lib/src/page.ll lib/src/page_lib.c lib/src/fletllvm-lib.c host.c -Ilib/src -DFLETLLVM_PAGE=1 -DFROGLET_STANDALONE=1 \
    -DFROGLET_TRACK_ALLOCATIONS -Wno-override-module -lm -fsanitize=address,undefined -fno-sanitize-recover=undefined -o driven > driven.txt 2>&1 ||
    { head -30 driven.txt; exit 1; }
./driven > driven.out 2> driven.err &
driven=$!
# A page that holds its host never ends by itself.
for _ in $(seq 1 600); do kill -0 $driven 2> /dev/null || break; sleep 0.1; done
kill $driven 2> /dev/null && echo "it holds its host for a minute" >> driven.out
wait $driven 2> /dev/null
if diff expected.txt driven.out && [ ! -s driven.err ]; then echo "ok    a page's awaits go on, and its host is never held"
else head -20 driven.err; echo "FAIL  a page's awaits"; exit 1; fi
