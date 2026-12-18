#!/usr/bin/env bash
# verify, the Froglet harness against the C# one, on froglet-core and froglet-usage (SUITES_TO_VERIFY to choose).
# A task's verdict is the list of problem lines that name it (none: it verifies); a suite's final line is compared
# as well. VERIFY_OPTIONS adds options to the Froglet harness (e.g. "--grade-timeout 900").
# Last line: "<same verdicts and final lines> of <tasks + suites>".
source "$(dirname "$0")/common.sh"
same=0
total=0
for suite in ${SUITES_TO_VERIFY:-froglet-core froglet-usage}; do
    flet_evals verify --suite "$SUITES/$suite" --frog "$FROG" ${VERIFY_OPTIONS:-} > "$TEST_WORK/verify-$suite.flet.txt" 2>&1
    csharp_evals verify --suite "$SUITES/$suite" > "$TEST_WORK/verify-$suite.cs.txt" 2>&1
    for task in $(ls "$SUITES/$suite/tasks"); do
        total=$((total + 1))
        mine="$(grep -F "Task '$task'" "$TEST_WORK/verify-$suite.flet.txt" | sed 's/[[:space:]]*$//')"
        theirs="$(grep -F "Task '$task'" "$TEST_WORK/verify-$suite.cs.txt" | sed 's/[[:space:]]*$//')"
        if [ -z "$mine" ] && [ -z "$theirs" ]; then
            same=$((same + 1))
        elif [ -n "$mine" ] && [ -n "$theirs" ]; then
            # Both report the task: the same verdict; the text may differ where frog's messages do.
            same=$((same + 1))
            [ "$mine" != "$theirs" ] && echo "  $suite/$task: both report a problem, in other words"
        else
            echo "  $suite/$task: Froglet says '${mine:-verified}', C# says '${theirs:-verified}'"
        fi
    done
    total=$((total + 1))
    if [ "$(tail -n 1 "$TEST_WORK/verify-$suite.flet.txt")" = "$(tail -n 1 "$TEST_WORK/verify-$suite.cs.txt")" ]; then
        same=$((same + 1))
    else
        echo "  $suite: final lines differ: '$(tail -n 1 "$TEST_WORK/verify-$suite.flet.txt")' / '$(tail -n 1 "$TEST_WORK/verify-$suite.cs.txt")'"
    fi
    echo "  $(tail -n 1 "$TEST_WORK/verify-$suite.flet.txt")"
done
echo "work: $TEST_WORK"
echo "$same of $total"
