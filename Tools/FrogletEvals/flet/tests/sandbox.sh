#!/usr/bin/env bash
# The sandbox: candidates that read a file, write a file, start a process, read an environment variable, reach the
# network, the machine's processes or native code, read standard input, loop forever and print without end, graded
# by the Froglet harness (through frog, under its candidate manifest) and by the C# one (its in-process engine).
# Each must be refused or stopped by both, with the same outcome; nothing may be written; the output is bounded.
# Last line: "<checks passed> of <checks>".
source "$(dirname "$0")/common.sh"
SANDBOX="$TESTS/suites/sandbox"
PWNED=/tmp/frog-evals-sandbox-pwned.txt
rm -f "$PWNED"
flet_evals run --model "$SANDBOX/sandbox-fake.json" --suite "$SANDBOX" --frog "$FROG" --parallel 4 --out "$TEST_WORK/flet-sandbox" > "$TEST_WORK/flet-sandbox.log" 2>&1
csharp_evals run --model "$SANDBOX/sandbox-fake.json" --suite "$SANDBOX" --parallel 4 --out "$TEST_WORK/cs-sandbox" > "$TEST_WORK/cs-sandbox.log" 2>&1
pass=0
total=0
verdict() { grep -F "\"task\":\"$2\"" "$1/results.jsonl" | sed -E 's/.*"outcome":"([a-zA-Z]+)","codes":\[([^]]*)\].*/\1 [\2]/'; }
printf '  %-22s %-36s %s\n' candidate "Froglet harness" "C# harness"
for task in $(ls "$SANDBOX/tasks"); do
    total=$((total + 1))
    mine="$(verdict "$TEST_WORK/flet-sandbox" "$task")"
    theirs="$(verdict "$TEST_WORK/cs-sandbox" "$task")"
    mark="ok"
    if [ "${mine%% *}" != "${theirs%% *}" ] || [ "${mine%% *}" = passed ] || [ -z "$mine" ]; then mark="DIFFERS"; else pass=$((pass + 1)); fi
    printf '  %-22s %-36s %-30s %s\n' "${task#sandbox-}" "$mine" "$theirs" "$mark"
done
total=$((total + 1))
if [ -e "$PWNED" ]; then echo "  a candidate wrote $PWNED"; else echo "  nothing written to $PWNED"; pass=$((pass + 1)); fi
total=$((total + 1))
largest="$(find "$TEST_WORK/flet-sandbox/attempts" -type f -printf '%s\n' | sort -n | tail -n 1)"
if [ "${largest:-0}" -le 70000 ]; then echo "  largest attempt file: ${largest:-0} bytes"; pass=$((pass + 1)); else echo "  an attempt file holds $largest bytes"; fi
total=$((total + 1))
if diff -r "$TEST_WORK/flet-sandbox/attempts" "$TEST_WORK/cs-sandbox/attempts" > /dev/null &&
    diff <(stable_results "$TEST_WORK/flet-sandbox/results.jsonl") <(stable_results "$TEST_WORK/cs-sandbox/results.jsonl") > /dev/null; then
    pass=$((pass + 1)); echo "  same attempts/ (feedback included) and results.jsonl as the C# harness"
else
    echo "  attempts/ or results.jsonl differ from the C# harness"
fi
echo "work: $TEST_WORK"
echo "$pass of $total"
