#!/usr/bin/env bash
# repair on a stored run of froglet-core, the Froglet harness against the C# one, counts only: both repair the run
# (outputs under TEST_WORK, never in the run), then tests/repair/compare.sh compares their repair.jsonl (outcomes, rule
# names and counts; no answer is printed). Last line: "<checks passed> of <checks>".
#   bash tests/repair_core.sh <stored run folder>
#   FIX_FROG  the Froglet-written frog whose frog fix is the box (required, an absolute path)
#   FIX_ROOT  the checkout it reads its runtime from (default: this repository)
source "$(dirname "$0")/common.sh"
source "$TESTS/repair/compare.sh"
: "${FIX_FROG:?FIX_FROG must name the Froglet-written frog, whose frog fix is the box}"
FIX_ROOT="${FIX_ROOT:-$REPO}"
RUN="${1:?usage: repair_core.sh <stored run of froglet-core>}"
CORE="$SUITES/froglet-core"
PARALLEL="${PARALLEL:-4}"
pass=0
total=0

exited() {
    total=$((total + 1))
    if [ "$1" -eq 0 ]; then pass=$((pass + 1)); echo "  $2: exit 0 in $4 s"; else echo "  $2: exit $1 ($3)"; fi
}

echo "stored run $RUN ($(wc -l < "$RUN/results.jsonl") attempts)"
start=$(date +%s)
csharp_evals repair --run "$RUN" --suite "$CORE" --parallel "$PARALLEL" --out "$TEST_WORK/cs-repair" > "$TEST_WORK/cs-repair.log" 2>&1
exited $? "repair, C#" "$TEST_WORK/cs-repair.log" "$(( $(date +%s) - start ))"
start=$(date +%s)
flet_evals repair --run "$RUN" --suite "$CORE" --parallel "$PARALLEL" --frog "$FROG" --fix-frog "$FIX_FROG" --fix-root "$FIX_ROOT" \
    --out "$TEST_WORK/flet-repair" > "$TEST_WORK/flet-repair.log" 2>&1
exited $? "repair, this harness" "$TEST_WORK/flet-repair.log" "$(( $(date +%s) - start ))"

compare_repairs core "$TEST_WORK/cs-repair" "$TEST_WORK/flet-repair"
echo "work: $TEST_WORK"
echo "$pass of $total"
