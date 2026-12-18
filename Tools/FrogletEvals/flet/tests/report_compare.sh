#!/usr/bin/env bash
# report and compare, the Froglet harness against the C# one, on run folders (RUNS: a folder holding run folders,
# such as the work folder parity_run.sh leaves; default: a reference run and a failing fake run made here).
# report: the same output and the same summary.md and summary.json, written from a copy of each results.jsonl.
# compare: the same output for every pair of runs in order. Last line: "<identical> of <checks>".
source "$(dirname "$0")/common.sh"
CORE="$SUITES/froglet-core"
if [ -z "${RUNS:-}" ]; then
    RUNS="$TEST_WORK/runs"
    mkdir -p "$RUNS"
    fake_profile "$TEST_WORK/nocompile.json" fake-nocompile nocompile "$CORE"
    csharp_evals run --model reference --suite "$CORE" --conditions bare,skill --out "$RUNS/reference" > /dev/null 2>&1
    csharp_evals run --model "$TEST_WORK/nocompile.json" --suite "$CORE" --conditions bare,bare-check --out "$RUNS/nocompile" > /dev/null 2>&1
    csharp_evals run --model reference --suite "$SUITES/froglet-usage" --tasks text- --conditions bare --out "$RUNS/usage-text" > /dev/null 2>&1
fi
pass=0
total=0
runs=()
for run in "$RUNS"/*/; do
    [ -f "$run/results.jsonl" ] && runs+=("${run%/}")
done
for run in "${runs[@]}"; do
    name="$(basename "$run")"
    for side in flet cs; do
        mkdir -p "$TEST_WORK/report-$side/$name"
        cp "$run/results.jsonl" "$TEST_WORK/report-$side/$name/"
    done
    flet_evals report --out "$TEST_WORK/report-flet/$name" | sed "s|$TEST_WORK/report-flet|<out>|" > "$TEST_WORK/report-$name.flet.txt" 2>&1
    csharp_evals report --out "$TEST_WORK/report-cs/$name" | sed "s|$TEST_WORK/report-cs|<out>|" > "$TEST_WORK/report-$name.cs.txt" 2>&1
    total=$((total + 1))
    if cmp -s "$TEST_WORK/report-$name.flet.txt" "$TEST_WORK/report-$name.cs.txt" &&
        cmp -s "$TEST_WORK/report-flet/$name/summary.md" "$TEST_WORK/report-cs/$name/summary.md" &&
        cmp -s "$TEST_WORK/report-flet/$name/summary.json" "$TEST_WORK/report-cs/$name/summary.json"; then
        pass=$((pass + 1)); echo "  report $name: same"
    else
        echo "  report $name: differs"
    fi
done
for a in "${runs[@]}"; do
    for b in "${runs[@]}"; do
        [ "$a" = "$b" ] && continue
        total=$((total + 1))
        flet_evals compare --a "$a" --b "$b" > "$TEST_WORK/compare.flet.txt" 2>&1
        csharp_evals compare --a "$a" --b "$b" > "$TEST_WORK/compare.cs.txt" 2>&1
        if cmp -s "$TEST_WORK/compare.flet.txt" "$TEST_WORK/compare.cs.txt"; then
            pass=$((pass + 1)); echo "  compare $(basename "$a") $(basename "$b"): same"
        else
            echo "  compare $(basename "$a") $(basename "$b"): differs"
        fi
    done
done
echo "work: $TEST_WORK"
echo "$pass of $total"
