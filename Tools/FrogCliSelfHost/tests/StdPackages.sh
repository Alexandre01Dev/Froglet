#!/usr/bin/env bash
# Runs each Examples/Froglet/selfhost_std/*.flet on a self-hosted frog and compares its output with the .expected file
# beside it: the standard packages the self-hosted frog serves from its embedded host surface.
#
#   Tools/FrogCliSelfHost/tests/StdPackages.sh <self-hosted frog> [--cc <C compiler>]
#
# Exit 0 when every example prints what its .expected file says.
set -u
frog=${1:?usage: StdPackages.sh <self-hosted frog> [--cc <C compiler>]}
shift
root=$(cd "$(dirname "$0")/../../.." && pwd)
failed=0
total=0
for example in "$root"/Examples/Froglet/selfhost_std/*.flet; do
    expected=${example%.flet}.expected
    [ -f "$expected" ] || continue
    total=$((total + 1))
    actual=$("$frog" run "$@" --runtime "$root" "$example" 2>&1)
    if [ "$actual" == "$(cat "$expected")" ]; then
        echo "ok   $(basename "$example")"
    else
        echo "FAIL $(basename "$example")"
        diff <(echo "$actual") "$expected" | head -10
        failed=$((failed + 1))
    fi
done
echo "$((total - failed)) of $total examples give their expected output"
[ "$failed" -eq 0 ] && [ "$total" -gt 0 ]
