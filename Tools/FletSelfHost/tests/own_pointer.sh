#!/usr/bin/env bash
# A type of the program named `Pointer`, a record, a class or a generic, here or imported, is that type and not C's address.
# Before 2026-12-29 the run took it for an Int: a field, a parameter or a result of that type refused its own value, and
# `x is Pointer` was true of an Int and false of a Pointer. A module that has no such type keeps C's (address.flet).
# Each program prints its .txt.
#
#   Tools/FletSelfHost/tests/own_pointer.sh <native frog> <work folder>
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: own_pointer.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/program"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
cp "$here/own_pointer"/*.flet "$work/program/"
passed=0; total=0
for name in record class generic; do
    for mode in "" --dev; do
        total=$((total + 1))
        (cd "$work/program" && timeout 300 "$frog" run $mode --no-fix $name.flet > "$work/$name$mode.out" 2> "$work/$name$mode.log")
        code=$?
        if [ $code -eq 0 ] && diff "$work/$name$mode.out" "$here/own_pointer/$name.txt" > "$work/$name$mode.diff"; then passed=$((passed + 1)); echo "ok   $name$mode"
        else echo "FAIL $name$mode: exit $code: $(grep -m1 "^error" "$work/$name$mode.log")"; fi
    done
done
echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
