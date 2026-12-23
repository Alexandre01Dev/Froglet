#!/usr/bin/env bash
# A package whose syntax is lowered by its own Froglet (Extensions/PackageCode.flet, Cli/PackageCodeMachine.flet): the cases
# of the C# frog's own test, Tests/Froglet.Tests/FrogletLoweringTests.cs, with its package (package_code/shapes).
#
#   FROG=<a frog> bash Tools/FletSelfHost/tests/package_code.sh [work folder]      (FAST=1 leaves out the lowering that runs
#                                                                 to the end of its 200,000,000 instructions)
set -u
frog=${FROG:?set FROG to a frog}
here=$(cd "$(dirname "$0")" && pwd)
work=${1:-$(mktemp -d)}
failed=0; total=0
expect() { # <name> <granted: 0|1> <expected exit> <text the answer has> <program>
    total=$((total + 1)); local d="$work/$1"
    mkdir -p "$d"; cp -R "$here/package_code/shapes" "$d/"
    printf 'include std\npackage shapes\nfeature test.shapes%s\n' "$([ "$2" = 1 ] && echo ' lowering-code')" > "$d/project.pad"
    printf 'use test.shapes;\n\n%s\n' "$5" > "$d/game.flet"
    out=$("$frog" check --no-fix "$d/game.flet" 2>&1); code=$?
    if [ "$code" = "$3" ] && [[ "$out" == *"$4"* ]]; then echo "ok   $1"; else echo "FAIL $1 (exit $code)"; echo "$out" | head -6; failed=$((failed + 1)); fi
}
expect shape 1 0 "OK" $'shape Square { a; b; c; d; }\nprint(Square().count, squareFile());'
expect not-allowed 0 1 "lowering-code" "shape Square { a; b }"
[ -n "${FAST:-}" ] || expect spin 1 1 "FLET5001" "spin Thing { a; b }"
expect hog 1 1 "FLET5002" "hog Thing { a; b }"
expect foreign 1 1 "extern" "foreign Thing { a; b }"
expect clock 1 1 "does not compile without capabilities" "clock Thing { a; b }"
expect files 1 1 "does not compile without capabilities" "files Thing { a; b }"
expect broken 1 1 "lowers to, line 1" "broken Thing { a }"
expect refuse 1 1 "FLET1752: TS01: this shape has no sides (feature 'test.shapes')" $'refuse Thing {\n    a; b\n}'
expect refuse-place 1 1 "game.flet:4:5" $'refuse Thing {\n    a; b\n}'
expect place 1 0 "OK" 'String where = place { x }; print(where);'
echo "$((total - failed)) of $total cases answer as the C# frog does"
[ "$failed" = 0 ]
