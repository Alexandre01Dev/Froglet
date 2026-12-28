#!/usr/bin/env bash
# Proves that one place can hold a text or an object, then a number or a Bool: `var x: Any = "a"; x = 3;`. A native
# program gave back what the variable held as if it were still an address, and stopped at address 3.
#
# mixed_locals/<place>.flet does it in each place a program keeps a value in: a variable (turns, and failure for a
# function left by an error), a parameter, what a function returns, a field, an element of a list, a value of a map, a
# variable a function value shares, one written through a reference, one of the whole program, what an enum value or a
# record holds, a value of a generic function. Each prints <place>.txt natively, natively with every kind the code
# generator takes for granted checked (FROG_CHECK_KINDS=1), and on a page. tested asks such a variable for its type: a
# page answered that null was of any class, and that anything was of any record. mixed_locals/wrong.flet reads a field
# of a number: a native program ends with an error that says so.
#
# Where the frogs made between ed5d117c and the fix stopped (exit 139), and at which address:
#   turns.flet      numberLast, lines 32 and 33: `held = 3; return held;`         3
#   failure.flet    fails, lines 9 to 11: `first = n;`, then the error is thrown  1
#   parameter.flet  intToText, line 12: a text written over the Int given         1
#   returned.flet   intLast, lines 27 and 28: `held = 5; return held;`            5
#   wrong.flet      main, line 14: a field read of the number                     3
#
#   Tools/FletSelfHost/tests/mixed_locals.sh <native frog> <work folder> [<FletVm binary>]
#
# The arguments and the output are those of tests/shortcuts.sh.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: mixed_locals.sh <native frog> <work folder> [<FletVm binary>]"
frog=${1:?$usage}
work=${2:?$usage}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/program"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
cp "$here/mixed_locals"/*.flet "$work/program/"
cd "$work/program" || exit 2
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}
[ -n "$fletvm" ] || echo "skip fletvm: no FletVm binary given"

for place in turns failure parameter returned field element map captured reference global payload generic tested; do
    { cat "$here/mixed_locals/$place.txt"; echo "exit 0"; } > "$work/$place.want"
    timeout 300 "$frog" run --gc-warning off $place.flet > "$work/$place.out" 2>&1; echo "exit $?" >> "$work/$place.out"
    check $place "$work/$place.out" "$work/$place.want"
    FROG_CHECK_KINDS=1 timeout 300 "$frog" run --gc-warning off $place.flet > "$work/$place.kinds" 2>&1; echo "exit $?" >> "$work/$place.kinds"
    check $place-kinds "$work/$place.kinds" "$work/$place.want"
    if [ -n "$fletvm" ]; then
        timeout 300 "$frog" build --bytecode $place.flet -o "$work/$place.fletbc" > "$work/$place.log" 2>&1
        FLETVM_FILE=$work/$place.fletbc timeout 30 "$fletvm" > "$work/$place.vm" 2>&1 < /dev/null
        check $place-fletvm "$work/$place.vm" "$here/mixed_locals/$place.txt"
    fi
    timeout 300 "$frog" build --target web $place.flet -o "$work/web-$place" > "$work/$place.log" 2>&1
    timeout 30 node "$here/shortcuts_web.mjs" "$work/web-$place/$place.js" > "$work/$place.web" 2>&1
    check $place-web "$work/$place.web" "$here/mixed_locals/$place.txt"
done

timeout 300 "$frog" run --gc-warning off wrong.flet > "$work/wrong.out" 2>&1; echo "exit $?" >> "$work/wrong.out"
grep -E '^(before$|error FLET|exit)' "$work/wrong.out" > "$work/wrong.got"
printf 'before\nerror FLET2401: Field access requires a Froglet object.\nexit 2\n' > "$work/wrong.want"
check wrong-type "$work/wrong.got" "$work/wrong.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
