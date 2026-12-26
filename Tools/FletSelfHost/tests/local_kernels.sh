#!/usr/bin/env bash
# FROG=/path/to/frog bash Tools/FletSelfHost/tests/local_kernels.sh
set -euo pipefail
frog=${FROG:?set FROG to a built frog}
examples=$(cd "$(dirname "$0")/../../../Examples/modular/kernels" && pwd)

imports() {
    local lowered actual
    lowered=$("$frog" lower "$examples/math.$1")
    # Compare paths, independent of the generated aliases and order of discovery.
    actual=$(sed -n 's/^include "\([^"]*\)" as .*/\1/p' <<< "$lowered" | LC_ALL=C sort)
    diff -u <(echo "$2") <(echo "$actual")
    echo "ok   $1 imports"
}
imports minic $'froglet.kernel/int32.flet\nfroglet.kernel/pointer.flet'
imports minigo 'froglet.kernel/slice.flet'

if diagnostic=$("$frog" lower "$examples/refused/cross-function.minic" 2>&1); then
    echo "a goto reached another function's label" >&2
    exit 1
fi
grep -Fq "FLW1101: no label is named 'done'" <<< "$diagnostic" || { echo "$diagnostic" >&2; exit 1; }
echo "ok   labels are local to a function"

output=$("$frog" run --dev "$examples/main.flet")
diff -u <(echo $'-2147483648\n2147483648\n2147483648\n42\n42\n42\n41') <(echo "$output")
echo "ok   both languages and std in one program"
"$frog" test --dev "$examples/kernels_test.flet"
