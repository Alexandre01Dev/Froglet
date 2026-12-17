#!/usr/bin/env bash
# The command grader (suite.json "grader": "command"), on python-core: verify gives the same final line, and runs
# of the reference model and of four fake profiles (reference, nocompile, wrong, nocode) under bare and bare-check
# write the same files as the C# harness (with --allow-unsandboxed: the fake replies are the suite's own files).
# Needs python3 (the suite's grader is "py|python3 grade.py").
# Last line: "<checks passed> of <checks>".
source "$(dirname "$0")/common.sh"
PY="$SUITES/python-core"
pass=0
total=0
flet_evals verify --suite "$PY" > "$TEST_WORK/verify.flet.txt" 2>&1
csharp_evals verify --suite "$PY" > "$TEST_WORK/verify.cs.txt" 2>&1
total=$((total + 1))
if cmp -s "$TEST_WORK/verify.flet.txt" "$TEST_WORK/verify.cs.txt"; then pass=$((pass + 1)); echo "  verify: same output ($(tail -n 1 "$TEST_WORK/verify.cs.txt"))"; else echo "  verify: differs"; fi
same_run() {
    local name="$1"
    total=$((total + 1))
    if diff <(stable_results "$TEST_WORK/flet-$name/results.jsonl") <(stable_results "$TEST_WORK/cs-$name/results.jsonl") > /dev/null &&
        cmp -s "$TEST_WORK/flet-$name/summary.json" "$TEST_WORK/cs-$name/summary.json" &&
        cmp -s "$TEST_WORK/flet-$name/summary.md" "$TEST_WORK/cs-$name/summary.md" &&
        diff -r "$TEST_WORK/flet-$name/attempts" "$TEST_WORK/cs-$name/attempts" > "$TEST_WORK/$name.attempts.diff"; then
        pass=$((pass + 1)); echo "  $name: same files"
    else
        echo "  $name: differs (see $TEST_WORK)"
    fi
}
flet_evals run --model reference --suite "$PY" --parallel 4 --out "$TEST_WORK/flet-reference" > /dev/null 2>&1
csharp_evals run --model reference --suite "$PY" --parallel 4 --out "$TEST_WORK/cs-reference" > /dev/null 2>&1
same_run reference
for mode in reference nocompile wrong nocode; do
    fake_profile "$TEST_WORK/fake-$mode.json" "fake-$mode" "$mode" "$PY"
    flet_evals run --model "$TEST_WORK/fake-$mode.json" --suite "$PY" --allow-unsandboxed --parallel 4 --out "$TEST_WORK/flet-fake-$mode" > /dev/null 2>&1
    csharp_evals run --model "$TEST_WORK/fake-$mode.json" --suite "$PY" --allow-unsandboxed --parallel 4 --out "$TEST_WORK/cs-fake-$mode" > /dev/null 2>&1
    same_run "fake-$mode"
done
echo "work: $TEST_WORK"
echo "$pass of $total"
