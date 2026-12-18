#!/usr/bin/env bash
# Long children. std.process stops a child after 30 seconds (FLET3005): tests/long_child shows it with a child of
# 45 s. The harness starts model calls as jobs instead (a detached bash, and a marker file it waits for), so a fake
# model that takes 45 s answers, and the profile's own timeoutSeconds still stops one that takes too long.
# Last line: "<checks passed> of <checks>".
source "$(dirname "$0")/common.sh"
CORE="$SUITES/froglet-core"
pass=0
total=0

echo "std.process with a 45 s child:"
started="$(date +%s.%N)"
direct="$(cd "$TESTS/long_child" && "$FROG_EVALS_HOST" run 2>&1 | tail -n 1)"
echo "  $direct (after $(awk -v s="$started" -v e="$(date +%s.%N)" 'BEGIN{printf "%.1f", e-s}') s)"
total=$((total + 1)); [[ "$direct" == stopped:\ FLET3005* ]] && pass=$((pass + 1))

fake_profile "$TEST_WORK/slow45.json" fake-slow45 slow "$CORE" 120 45
flet_evals run --model "$TEST_WORK/slow45.json" --suite "$CORE" --tasks basics-gcd --conditions bare --frog "$FROG" \
    --out "$TEST_WORK/slow45" > "$TEST_WORK/slow45.log" 2>&1
line="$(grep -F '[1]' "$TEST_WORK/slow45.log")"
elapsed="$(sed -E 's/.*"elapsedMs":([0-9.]+).*/\1/' "$TEST_WORK/slow45/results.jsonl")"
echo "fake model of 45 s, timeoutSeconds 120:"
echo "  $line (elapsedMs $elapsed)"
total=$((total + 1)); [[ "$line" == *"solved at round 1"* ]] && pass=$((pass + 1))
total=$((total + 1)); awk -v e="$elapsed" 'BEGIN{exit !(e >= 45000 && e < 60000)}' && pass=$((pass + 1))

fake_profile "$TEST_WORK/slow45t10.json" fake-slow45-t10 slow "$CORE" 10 45
flet_evals run --model "$TEST_WORK/slow45t10.json" --suite "$CORE" --tasks basics-gcd --conditions bare --frog "$FROG" \
    --out "$TEST_WORK/slow45t10" 2>&1 | stamp_lines > "$TEST_WORK/slow45t10.log"
line="$(grep -F '[1]' "$TEST_WORK/slow45t10.log" | cut -d' ' -f2-)"
seconds="$(run_seconds "$TEST_WORK/slow45t10.log")"
echo "fake model of 45 s, timeoutSeconds 10:"
echo "  $line (the call took $seconds s)"
total=$((total + 1)); [[ "$line" == *"no answer: 'bash' did not answer in 10 s."* ]] && pass=$((pass + 1))
total=$((total + 1)); awk -v s="$seconds" 'BEGIN{exit !(s >= 10 && s < 20)}' && pass=$((pass + 1))
total=$((total + 1))
if pgrep -f "fake.sh slow $CORE 45" > /dev/null; then echo "  the stopped fake model still runs"; else echo "  the stopped fake model is gone"; pass=$((pass + 1)); fi
echo "work: $TEST_WORK"
echo "$pass of $total"
