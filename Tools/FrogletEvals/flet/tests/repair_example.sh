#!/usr/bin/env bash
# repair on Examples/evals/repair, the Froglet harness against the C# one. The scripted model habits.json answers four
# tasks of froglet-core with the habits of other languages; `run` of this harness stores its answers, then the C#
# repair (the rules of Repair/froglet-rules.json) and this harness's repair (frog fix of FIX_FROG) replay that run.
# Checks: the run and both repairs exit 0; the C# box rescues all four, as Examples/evals/README.md says; neither
# repair writes into the run; an --out inside the run and a --fix-frog naming no file are refused; then
# tests/repair/compare.sh.
# Last line: "<checks passed> of <checks>".
#   FIX_FROG  the Froglet-written frog whose frog fix is the box (required, an absolute path)
#   FIX_ROOT  the checkout it reads its runtime from (default: this repository)
source "$(dirname "$0")/common.sh"
source "$TESTS/repair/compare.sh"
: "${FIX_FROG:?FIX_FROG must name the Froglet-written frog, whose frog fix is the box}"
FIX_ROOT="${FIX_ROOT:-$REPO}"
EXAMPLE="$REPO/Examples/evals/repair"
CORE="$SUITES/froglet-core"
TASKS=strings-palindrome,collections-primes,lambdas-apply-compose,nullable-greeting
pass=0
total=0

exited() {
    total=$((total + 1))
    if [ "$1" -eq 0 ]; then pass=$((pass + 1)); echo "  $2: exit 0"; else echo "  $2: exit $1 ($3)"; fi
}

fingerprint() { (cd "$1" && find . -type f -print0 | sort -z | xargs -0 md5sum); }

echo "habits.json, 4 tasks of froglet-core under skill"
flet_evals run --model "$EXAMPLE/habits.json" --suite "$CORE" --conditions skill --tasks "$TASKS" --frog "$FROG" \
    --out "$TEST_WORK/habits" > "$TEST_WORK/run.log" 2>&1
exited $? "run (this harness)" "$TEST_WORK/run.log"
fingerprint "$TEST_WORK/habits" > "$TEST_WORK/habits.before"

csharp_evals repair --run "$TEST_WORK/habits" --suite "$CORE" --out "$TEST_WORK/cs-repair" > "$TEST_WORK/cs-repair.log" 2>&1
exited $? "repair, C#" "$TEST_WORK/cs-repair.log"
flet_evals repair --run "$TEST_WORK/habits" --suite "$CORE" --frog "$FROG" --fix-frog "$FIX_FROG" --fix-root "$FIX_ROOT" \
    --out "$TEST_WORK/flet-repair" > "$TEST_WORK/flet-repair.log" 2>&1
exited $? "repair, this harness" "$TEST_WORK/flet-repair.log"

total=$((total + 1))
rescued="$(jq -s 'map(select(.rescued)) | length' "$TEST_WORK/cs-repair/repair.jsonl" 2> /dev/null)"
if [ "$rescued" = 4 ]; then pass=$((pass + 1)); echo "  the C# box rescues the 4 answers"; else echo "  the C# box rescues ${rescued:-?} answers, not 4"; fi

total=$((total + 1))
if fingerprint "$TEST_WORK/habits" | cmp -s - "$TEST_WORK/habits.before"; then
    pass=$((pass + 1)); echo "  the run is unchanged"
else
    echo "  the run changed"
fi

total=$((total + 1))
flet_evals repair --run "$TEST_WORK/habits" --suite "$CORE" --frog "$FROG" --fix-frog "$FIX_FROG" --out "$TEST_WORK/habits/x" \
    > "$TEST_WORK/inside.log" 2>&1
code=$?
if [ "$code" -eq 2 ] && grep -q "is inside the run" "$TEST_WORK/inside.log" && [ ! -e "$TEST_WORK/habits/x" ]; then
    pass=$((pass + 1)); echo "  --out inside the run: refused"
else
    echo "  --out inside the run: exit $code ($TEST_WORK/inside.log)"
fi

total=$((total + 1))
flet_evals repair --run "$TEST_WORK/habits" --suite "$CORE" --frog "$FROG" --fix-frog "$TEST_WORK/no-such-frog" \
    --out "$TEST_WORK/missing-repair" > "$TEST_WORK/missing.log" 2>&1
code=$?
if [ "$code" -eq 2 ] && grep -q "fix-frog: no file" "$TEST_WORK/missing.log" && [ ! -e "$TEST_WORK/missing-repair" ]; then
    pass=$((pass + 1)); echo "  --fix-frog naming no file: refused"
else
    echo "  --fix-frog naming no file: exit $code ($TEST_WORK/missing.log)"
fi

compare_repairs habits "$TEST_WORK/cs-repair" "$TEST_WORK/flet-repair"
echo "work: $TEST_WORK"
echo "$pass of $total"
