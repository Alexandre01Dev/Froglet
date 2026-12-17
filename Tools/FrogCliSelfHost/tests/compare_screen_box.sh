#!/usr/bin/env bash
# Compares each screen repaired by ScreenBox.sh (<work>/fixed/<task>/app.fletx) with the reference solution of its
# task (<suite>/tasks/<task>/solution.fletx), for the attempts folder built by inject_screen_mistakes.sh. Prints one
# line per task, `identical` or `differs` with the first differing lines, then `N of M come back identical`.
#
#   Tools/FrogCliSelfHost/tests/compare_screen_box.sh <ScreenBox work folder> <suite folder>...
set -u
work=$(cd "${1:?usage: compare_screen_box.sh <work folder> <suite folder>...}" && pwd)
shift
total=0; same=0
for dir in "$work"/fixed/*/; do
    task=$(basename "$dir")
    ref=""
    for suite in "$@"; do [ -f "$suite/tasks/$task/solution.fletx" ] && ref=$suite/tasks/$task/solution.fletx; done
    [ -n "$ref" ] || continue
    total=$((total + 1))
    if cmp -s "$ref" "$dir/app.fletx"; then
        echo "identical $task"; same=$((same + 1))
    else
        echo "differs   $task"
        diff "$ref" "$dir/app.fletx" | head -6 | sed 's/^/          /'
    fi
done
echo "$same of $total come back identical"
