#!/usr/bin/env bash
# --parallel: 12 tasks of froglet-core with a fake model that takes 3 s per answer, at --parallel 1 and at
# --parallel 6. The model calls overlap (the fake logs when each starts and ends), the run takes about 6 s instead of
# 36, and the files written are the same. Last line: "<checks passed> of <checks>".
source "$(dirname "$0")/common.sh"
CORE="$SUITES/froglet-core"
SLICE="$(ls "$CORE/tasks" | head -n 12 | paste -sd, -)"
pass=0
total=0
for n in 1 6; do
    log="$TEST_WORK/calls-$n.log"
    : > "$log"
    fake_profile "$TEST_WORK/slow-$n.json" fake-slow slow "$CORE" 60 3 "$log"
    flet_evals run --model "$TEST_WORK/slow-$n.json" --suite "$CORE" --tasks "$SLICE" --conditions bare --frog "$FROG" --parallel "$n" \
        --out "$TEST_WORK/parallel-$n" 2>&1 | stamp_lines > "$TEST_WORK/parallel-$n.log"
    seconds="$(run_seconds "$TEST_WORK/parallel-$n.log")"
    overlap="$(sort -k2 -n "$log" | awk '$1=="start"{c++; if(c>m)m=c} $1=="end"{c--} END{print m+0}')"
    echo "  --parallel $n: $(grep -c '^start' "$log") calls, at most $overlap at once, $seconds s from the first call to the summary"
    eval "seconds_$n=$seconds overlap_$n=$overlap"
done
total=$((total + 1)); [ "$overlap_6" -eq 6 ] && pass=$((pass + 1)) || echo "  expected 6 calls at once at --parallel 6"
total=$((total + 1)); [ "$overlap_1" -eq 1 ] && pass=$((pass + 1)) || echo "  expected 1 call at once at --parallel 1"
total=$((total + 1))
if awk -v s="$seconds_6" 'BEGIN{exit !(s < 12)}'; then pass=$((pass + 1)); else echo "  --parallel 6 took $seconds_6 s (expected about 6)"; fi
total=$((total + 1))
if diff <(stable_results "$TEST_WORK/parallel-1/results.jsonl") <(stable_results "$TEST_WORK/parallel-6/results.jsonl") > /dev/null &&
    cmp -s "$TEST_WORK/parallel-1/summary.json" "$TEST_WORK/parallel-6/summary.json" &&
    cmp -s "$TEST_WORK/parallel-1/summary.md" "$TEST_WORK/parallel-6/summary.md" &&
    diff -r "$TEST_WORK/parallel-1/attempts" "$TEST_WORK/parallel-6/attempts" > /dev/null; then
    pass=$((pass + 1)); echo "  same results.jsonl (sorted, without times), summary and attempts/ at --parallel 1 and 6"
else
    echo "  the files differ between --parallel 1 and 6"
fi
echo "work: $TEST_WORK"
echo "$pass of $total"
