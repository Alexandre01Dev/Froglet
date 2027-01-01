#!/usr/bin/env bash
# run, the Froglet harness against the C# one: the reference model on froglet-core (every condition), then six fake
# profiles on a 20-task slice under bare and bare-check (up to 3 rounds; nocompile and wrong under
# bare-check-explain too, whose feedback holds frog_explain's explanations). For each run: results.jsonl equal without
# elapsedMs (sorted), summary.json and summary.md equal, the attempts/ tree equal file for file.
# Last line: "<runs equal> of <runs>".
source "$(dirname "$0")/common.sh"
CORE="$SUITES/froglet-core"
SLICE="$(ls "$CORE/tasks" | head -n 20 | paste -sd, -)"
PARALLEL="${PARALLEL:-4}"
pass=0
total=0

compare_runs() {
    local name="$1" mine="$2" theirs="$3" ok=1
    if ! diff <(stable_results "$mine/results.jsonl") <(stable_results "$theirs/results.jsonl") > "$TEST_WORK/$name.results.diff"; then
        echo "  $name: results.jsonl differs ($(wc -l < "$TEST_WORK/$name.results.diff") diff lines, $TEST_WORK/$name.results.diff)"; ok=0
    fi
    for file in summary.json summary.md; do
        if ! cmp -s "$mine/$file" "$theirs/$file"; then echo "  $name: $file differs"; ok=0; fi
    done
    if ! diff -r "$mine/attempts" "$theirs/attempts" > "$TEST_WORK/$name.attempts.diff"; then
        echo "  $name: attempts/ differs ($(grep -c '^diff\|^Only' "$TEST_WORK/$name.attempts.diff") files, $TEST_WORK/$name.attempts.diff)"; ok=0
    fi
    total=$((total + 1))
    if [ "$ok" -eq 1 ]; then pass=$((pass + 1)); echo "  $name: same files"; fi
}

echo "reference model, froglet-core, every condition"
flet_evals run --model reference --suite "$CORE" --frog "$FROG" --parallel "$PARALLEL" --out "$TEST_WORK/flet-reference" > "$TEST_WORK/flet-reference.log" 2>&1
csharp_evals run --model reference --suite "$CORE" --parallel "$PARALLEL" --out "$TEST_WORK/cs-reference" > "$TEST_WORK/cs-reference.log" 2>&1
compare_runs reference "$TEST_WORK/flet-reference" "$TEST_WORK/cs-reference"

mkdir -p "$TEST_WORK/profiles"
for mode in reference nocompile wrong nocode fail timeout; do
    profile="$TEST_WORK/profiles/fake-$mode.json"
    if [ "$mode" = timeout ]; then
        fake_profile "$profile" "fake-$mode" slow "$CORE" 2 5
    else
        fake_profile "$profile" "fake-$mode" "$mode" "$CORE"
    fi
    conditions=bare,bare-check
    [ "$mode" = nocompile ] || [ "$mode" = wrong ] && conditions=bare,bare-check,bare-check-explain
    [ "$mode" = timeout ] && conditions=bare
    echo "fake-$mode, 20 tasks, $conditions"
    flet_evals run --model "$profile" --suite "$CORE" --tasks "$SLICE" --conditions "$conditions" --frog "$FROG" --parallel "$PARALLEL" \
        --out "$TEST_WORK/flet-$mode" > "$TEST_WORK/flet-$mode.log" 2>&1
    csharp_evals run --model "$profile" --suite "$CORE" --tasks "$SLICE" --conditions "$conditions" --parallel "$PARALLEL" \
        --out "$TEST_WORK/cs-$mode" > "$TEST_WORK/cs-$mode.log" 2>&1
    compare_runs "fake-$mode" "$TEST_WORK/flet-$mode" "$TEST_WORK/cs-$mode"
done
echo "work: $TEST_WORK"
echo "$pass of $total"
[ "$total" -gt 0 ] && [ "$pass" = "$total" ]
