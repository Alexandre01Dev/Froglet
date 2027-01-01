#!/usr/bin/env bash
# What leaving a block owes (`defer`, `finally`, `using`), on every live backend. Before 2026-12-27 a wrong answer, and
# nothing said:
#   cleanups/unreached.flet  a `defer` the program had not reached ran when an error left its block;
#   cleanups/names.flet      a cleanup read the variable of an inner block that had taken its name;
#   cleanups/once.flet       a cleanup that failed ran twice and the others not at all, a `catch` it was outside of
#                            took its error, and a `defer` ran before the `finally` of a `try` inside its block.
#   cleanups/rethrown.flet   on FletVm and the web, `throw;` and the end of a cleanup threw again the last error caught,
#                            when a break, a continue, a return or another error had left its `catch`.
# Each program prints its .txt.
#
#   Tools/FletSelfHost/tests/cleanups.sh <native frog> <work folder> [<FletVm binary>]
#
# The arguments and the output are those of tests/shortcuts.sh.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: cleanups.sh <native frog> <work folder> [<FletVm binary>]"
frog=${1:?$usage}
work=${2:?$usage}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/program"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
cp "$here/cleanups"/*.flet "$work/program/"
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}
[ -n "$fletvm" ] || echo "skip fletvm: no FletVm binary given"
for name in unreached names once rethrown; do
    want=$here/cleanups/$name.txt
    (cd "$work/program" && timeout 300 "$frog" run --no-fix $name.flet > "$work/$name-llvm.out" 2> "$work/$name-llvm.log")
    check $name-llvm "$work/$name-llvm.out" "$want"
    (cd "$work/program" && timeout 300 "$frog" build --target web $name.flet -o "$work/$name-web" > "$work/$name-web.log" 2>&1)
    timeout 30 node "$here/shortcuts_web.mjs" "$work/$name-web/$name.js" > "$work/$name-web.out" 2>&1
    check $name-web "$work/$name-web.out" "$want"
    [ -n "$fletvm" ] || continue
    (cd "$work/program" && timeout 300 "$frog" build --bytecode $name.flet -o "$work/$name.fletbc" > "$work/$name-bytecode.log" 2>&1)
    FLETVM_FILE=$work/$name.fletbc timeout 30 "$fletvm" > "$work/$name-fletvm.out" 2>&1 < /dev/null
    check $name-fletvm "$work/$name-fletvm.out" "$want"
done

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
