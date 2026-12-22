#!/usr/bin/env bash
# The values a page shares with a program: collections, futures, integers of a fixed width and lengths. Each program of
# tests/page-values/ is built with `frog build --target web`, its script is run by Node.js, and what it prints must be
# what the C# virtual machine prints (<name>.txt).
#
#   FROG=<a frog> bash Tools/FrogCliSelfHost/tests/PageValues.sh [work folder]
#
# RUNTIME=source runs the pages on this tree's page runtime (web/froglet-vm.js) instead of the one inside FROG.
set -u
frog=${FROG:?set FROG to a frog}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
mkdir -p "$work"
failed=0; total=0
for source in "$here"/page-values/*.flet; do
    name=$(basename "$source" .flet); total=$((total + 1)); out=$work/$name
    rm -rf "$out"
    if ! "$frog" build --target web "$source" -o "$out" > "$work/$name.log" 2>&1; then
        echo "FAIL $name: it does not build"; tail -5 "$work/$name.log"; failed=$((failed + 1)); continue
    fi
    if [ "${RUNTIME:-}" = source ]; then
        { grep -v '^//' "$root/Froglet.Js/Web/froglet-lib.js"; grep -v '^//' "$here/../web/froglet-vm.js"; } > "$out/froglet-vm.js"
    fi
    echo '{"type":"module"}' > "$out/package.json"
    (cd "$out" && node "$name.js" > "$work/$name.got" 2>&1)
    if diff "$here/page-values/$name.txt" "$work/$name.got" > "$work/$name.diff"; then
        echo "ok   $name"
    else
        echo "FAIL $name"; head -8 "$work/$name.diff"; failed=$((failed + 1))
    fi
done
echo "$((total - failed)) of $total pages print what the program prints"
[ "$failed" = 0 ]
