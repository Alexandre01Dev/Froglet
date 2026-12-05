#!/usr/bin/env bash
# The second pass of the compile-times report, after run-all.sh (it reuses run-all.sh's kernels, generated programs
# and the paged packages it kept): where the Froglet compiler's time goes, and what a ReadyToRun frog would save.
#
#   BENCH=…/FrogletBenchmarks(.exe) built from this tree   FROG_R2R=…/frog-r2r/frog(.exe)   profile.sh
#
# 1. The in-process phases again, with the runtime's counters per phase (JIT time, bytes allocated, collections;
#    CompileTimesCommand's Probe), RUNS processes per input and order: results in $B/profile.jsonl.
# 2. The C compiler on the emitted C, written by this BENCH (program.c with a main, so -O2 keeps the program; the
#    harness before 2026-12-05 wrote none and gcc -O2 deleted every unreachable static function): results.jsonl,
#    lang froglet, tiers "cc -O0"/"cc -O2". Drop the older program.c rows first (the report says how).
# 3. frog check, cold, with the ReadyToRun build of frog (labels r2r-*): results.jsonl.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
B="${COMPILE_TIMES_BUILD:-$HOME/build/compile-times}"
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) PY="${PYTHON:-py -3}"; EXE=.exe ;;
  *) PY="${PYTHON:-python3}"; EXE= ;;
esac
BENCH="${BENCH:-$B/bench/FrogletBenchmarks$EXE}"
FROG_R2R="${FROG_R2R:-$B/frog-r2r/frog$EXE}"
RUNS="${RUNS:-3}"
STEPS="${STEPS:-phases cc r2r}"

entries=()
for k in "$B"/kernels/*.flet; do
  [[ -f "$k" ]] && entries+=("kernel-$(basename "$k" .flet)=$k")
done
entries+=("ecs=$(cd "$HERE/../../.." && pwd)/Examples/Froglet/ecs/main.flet")
paged=$(ls -d "$B"/paged/paged-packages.* 2>/dev/null | head -1 || true)
[[ -n "$paged" ]] && entries+=("paged_list=$paged/paged_list/paged_list_test.flet")
for stage in small medium large; do
  [[ -f "$B/gen-$stage/froglet/main.flet" ]] && entries+=("gen-$stage=$B/gen-$stage/froglet/main.flet")
done

for item in "${entries[@]}"; do
  label="${item%%=*}"; entry="${item#*=}"
  iterations=10; [[ $label == gen-large ]] && iterations=5
  if [[ " $STEPS " == *" phases "* && $label != kernel-* ]]; then
    for order in official-first phases-first; do
      flag=(); [[ $order == phases-first ]] && flag=(--phases-first)
      for run in $(seq 0 $((RUNS - 1))); do
        echo "profile $label $order #$run"
        (cd "$(dirname "$entry")" && "$BENCH" compile-times --entry "$entry" --iterations $iterations "${flag[@]}") \
          | grep '^{' \
          | $PY -c "import json,sys
for line in sys.stdin:
    row = json.loads(line); row.update(label='$label', lang='froglet', tier='inprocess-iteration', run=$run, order='$order')
    print(json.dumps(row))" >> "$B/profile.jsonl"
      done
    done
  fi
  if [[ " $STEPS " == *" cc "* ]]; then
    out="$B/emitted-c-main/$label"
    rm -rf "$out"
    (cd "$(dirname "$entry")" && "$BENCH" compile-times --entry "$entry" --iterations 1 --c-out "$out" >/dev/null)
    if [[ -f "$out/program.c" ]]; then
      $PY -I "$HERE/measure.py" --runs 5 emitted "$out" --label "$label"
    else
      echo "$label: no C emitted (the C backend refuses it)"
    fi
  fi
done

if [[ " $STEPS " == *" r2r "* && -x "$FROG_R2R" ]]; then
  for item in "${entries[@]}"; do
    label="${item%%=*}"; entry="${item#*=}"
    [[ $label == kernel-* ]] && continue
    FROG="$FROG_R2R" $PY -I "$HERE/measure.py" --runs 5 froglet "$entry" --label "r2r-$label" --no-inprocess --no-run
  done
fi
