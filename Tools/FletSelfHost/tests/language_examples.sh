#!/usr/bin/env bash
# The languages of Examples/modular/ whose programs run (Docs/LANG-WORKBENCH.md §3.10): what each program prints, natively.
#
#   FROG=<a built frog> bash Tools/FletSelfHost/tests/language_examples.sh
#
# FROG is the frog itself, with no argument.
set -uo pipefail
here=$(cd "$(dirname "$0")" && pwd)
examples=$(cd "$here/../../../Examples/modular" && pwd)
frog=${FROG:?set FROG to a frog}
passed=0; failed=0
check() { # <name> <expected> <got>
    if [ "$2" = "$3" ]; then passed=$((passed + 1)); echo "ok   $1"
    else failed=$((failed + 1)); echo "FAIL $1"; diff <(echo "$2") <(echo "$3") | head -20; fi
}
# Operations that are functions of a Froglet module, which calls C, and of a module in another language of the project.
check "language-logic, a program in the language" "$(printf '1024\n42')" "$($frog run --gc-warning off "$examples/language-logic/programs/main.robot" 2>&1)"
check "language-logic, the same functions from Froglet" 91 "$($frog run --gc-warning off "$examples/language-logic/main.flet" 2>&1)"
check "temperatures, signed numbers and subtraction" "$(printf '%s\n' -8 2 -2)" "$($frog run --gc-warning off "$examples/temperatures/main.temp" 2>&1)"
check "units, durations and distances" "$(printf '15\n10')" "$($frog run --gc-warning off --no-cache "$examples/units/main.units" 2>&1)"
check "grammar-doc, the example in the reference" 42 "$($frog run --gc-warning off "$examples/grammar-doc/answer.tally" 2>&1)"
weather="$examples/file-languages"
check "weather, default syntax" 12 "$($frog run --gc-warning off "$weather/today.temp" 2>&1)"
check "weather, second extension" 8 "$($frog run --gc-warning off "$weather/morning.degrees" 2>&1)"
check "weather, archived readings" -5 "$($frog run --gc-warning off "$weather/legacy/winter/night.temp" 2>&1)"
check "weather, exact report path" "$(printf '8\n12')" "$($frog run --gc-warning off "$weather/legacy/report.temp" 2>&1)"
division="$examples/division"
cmp "$division/integer/example.calc" "$division/decimal/example.calc" || exit 1
cmp "$division/integer/example.calc" "$division/symbolic/example.calc" || exit 1
check "division, integer quotient" 2 "$($frog run --gc-warning off "$division/integer/example.calc" 2>&1)"
check "division, floating-point quotient" 2.5 "$($frog run --gc-warning off "$division/decimal/example.calc" 2>&1)"
check "division, unevaluated fraction" "Fraction(5, 2)" "$($frog run --gc-warning off "$division/symbolic/example.calc" 2>&1)"
echo "$passed passed, $failed failed"
[ "$failed" -eq 0 ]
