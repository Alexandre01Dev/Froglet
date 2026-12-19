#!/usr/bin/env bash
# Proves the warning on `"$name"` (HANDOVER-gaps-after-p3.md, gap 7): Froglet prints `$name` as it is and interpolates
# `${name}` only, where Kotlin, Dart and PHP put the value. When the word after the dollar names a variable in scope the
# compiler written in Froglet warns (FLET1003, seen with `frog check --warnings`) and `frog fix` shows `"${name}"` as a
# repair to check, never applied; `\$name`, a dollar that is not a variable's name, `${...}` and a String the program
# means stay silent. The program still compiles and prints the same.
#
#   Tools/FletSelfHost/tests/dollar_names.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). One `FAIL` line per failing
# check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: dollar_names.sh <native frog> <work folder>}
work=${2:?usage: dollar_names.sh <native frog> <work folder>}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/p"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}
cat > "$work/p/main.flet" <<'FLET'
var name = "Ann";
var price = 5;
fun greet(who: String): String {
    return "Hello $who";
}
print("Hello $name, ${name} \$name $5 $unknown");
print(greet("Bo"), "costs \$price");
FLET
cp "$work/p/main.flet" "$work/before.flet"

# The warnings: one per dollar that names a variable in scope (a parameter included), each with its write.
(cd "$work/p" && timeout 300 "$frog" check --no-fix --warnings main.flet > "$work/check.out" 2>&1)
status=$?
{
    grep -o '^warning FLET1003' "$work/check.out"
    grep -o 'main.flet:[0-9]*:[0-9]*' "$work/check.out"
    grep -o '= write: .*' "$work/check.out"
    echo "exit $status"
} > "$work/check.got"
cat > "$work/check.want" <<'WANT'
warning FLET1003
warning FLET1003
main.flet:6:14
main.flet:4:19
= write: print("Hello ${name}, ${name} \$name $5 $unknown");
= write: return "Hello ${who}";
exit 0
WANT
check warnings "$work/check.got" "$work/check.want"

# Without --warnings, frog check says nothing of them.
(cd "$work/p" && timeout 300 "$frog" check --no-fix main.flet > "$work/plain.out" 2>&1)
{ grep -c 'FLET1003' "$work/plain.out"; } > "$work/plain.got"
echo 0 > "$work/plain.want"
check plain "$work/plain.got" "$work/plain.want"

# frog fix: both shown to check, none applied, the file left byte for byte.
(cd "$work/p" && timeout 300 "$frog" fix main.flet > "$work/fix.out" 2>&1)
{
    grep -c '^to check main.flet:[46] FLET1003' "$work/fix.out"
    cmp -s "$work/p/main.flet" "$work/before.flet" && echo unchanged
} > "$work/fix.got"
printf '2\nunchanged\n' > "$work/fix.want"
check fix "$work/fix.got" "$work/fix.want"

# The program runs as before: the dollar is printed as it is.
(cd "$work/p" && timeout 300 "$frog" run main.flet > "$work/run.out" 2>&1)
cat > "$work/run.want" <<'WANT'
Hello $name, Ann $name $5 $unknown
Hello $who costs $price
WANT
check run "$work/run.out" "$work/run.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
