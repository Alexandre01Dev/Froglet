#!/usr/bin/env bash
# prompt, byte for byte: every task of froglet-core under every condition, and 50 tasks of froglet-usage (every
# eighth) under every condition, printed by the Froglet harness and by the C# one.
# Last line: "<identical prompts> of <prompts>".
source "$(dirname "$0")/common.sh"
JOBS="${JOBS:-8}"
list="$TEST_WORK/prompts.txt"
: > "$list"
for suite in froglet-core froglet-usage; do
    tasks="$(ls "$SUITES/$suite/tasks")"
    [ "$suite" = froglet-usage ] && tasks="$(echo "$tasks" | awk 'NR % 8 == 1' | head -n 50)"
    for condition in $(ls "$SUITES/$suite/conditions" | sed 's/\.json$//'); do
        for task in $tasks; do echo "$suite $task $condition" >> "$list"; done
    done
done

one() {
    local suite="$1" task="$2" condition="$3" stem="$TEST_WORK/prompt-$1-$2-$3"
    flet_evals prompt --suite "$SUITES/$suite" --task "$task" --condition "$condition" --frog "$FROG" > "$stem.flet.txt" 2>&1
    csharp_evals prompt --suite "$SUITES/$suite" --task "$task" --condition "$condition" > "$stem.cs.txt" 2>&1
    if cmp -s "$stem.flet.txt" "$stem.cs.txt"; then echo same; rm -f "$stem.flet.txt" "$stem.cs.txt"; else echo "differs: $suite $task $condition"; fi
}
export -f one flet_evals csharp_evals
export TEST_WORK SUITES FROG FLET CSHARP_EVALS
xargs -P "$JOBS" -L 1 bash -c 'one "$0" "$1" "$2"' < "$list" > "$TEST_WORK/prompts.out"
grep -v '^same$' "$TEST_WORK/prompts.out" | head -n 20
echo "work: $TEST_WORK"
echo "$(grep -c '^same$' "$TEST_WORK/prompts.out") of $(wc -l < "$list")"
