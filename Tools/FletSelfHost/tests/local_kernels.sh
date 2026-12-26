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
imports classe 'froglet.kernel/capped.flet'
imports algebra 'froglet.kernel/symbolic.flet'

if diagnostic=$("$frog" lower "$examples/refused/cross-function.minic" 2>&1); then
    echo "a goto reached another function's label" >&2
    exit 1
fi
grep -Fq "FLW1101: no label is named 'done'" <<< "$diagnostic" || { echo "$diagnostic" >&2; exit 1; }
echo "ok   labels are local to a function"

output=$("$frog" run --dev "$examples/main.flet")
diff -u <(echo $'-2147483648\n2147483648\n100\n(x + (2 * x))\n42\n2147483648\n2147483648\n42\n42\n42\n41') <(echo "$output")
echo "ok   all four languages, Froglet and std in one program"

# Change just the score limit in a private copy. Compare every other output line verbatim.
work=$(mktemp -d "${TMPDIR:-/tmp}/local-kernels.XXXXXX")
cp "$examples"/{project.pad,main.flet,math.*,*.fgram} "$work/"
cp -R "$examples/froglet.kernel" "$work/"
sed 's/^const limit = 100;$/const limit = 75;/' "$examples/froglet.kernel/capped.flet" > "$work/froglet.kernel/capped.flet"
changed=$("$frog" run --dev "$work/main.flet")
diff -u <(sed '3s/^100$/75/' <<< "$output") <(echo "$changed")
echo "ok   changing the classroom limit from 100 to 75 changes only its result"
"$frog" test --dev "$examples/kernels_test.flet"
