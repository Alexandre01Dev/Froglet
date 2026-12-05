#!/usr/bin/env bash
# Every measurement of the compile-times report, in one go. Run it through the machine lock:
#   ~/src/frog-work/bin/work slot --heavy --timeout 10800 --mem-gb 6 -- Tools/FrogletBenchmarks/CompileTimes/run-all.sh
# Needs: FROG (the standalone frog, Tools/FrogCli/publish.sh), BENCH (FrogletBenchmarks built in Release), cargo,
# rustc, dotnet, go, clang. Results: $COMPILE_TIMES_BUILD/results.jsonl (one JSON row per sample), then
# summarize.py turns them into the report's tables. The perf/bench-rust branch provides the Rust kernels.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../../.." && pwd)"
export COMPILE_TIMES_BUILD="${COMPILE_TIMES_BUILD:-$HOME/build/compile-times}"
B="$COMPILE_TIMES_BUILD"
export FROG="${FROG:-$B/frog-publish/frog}"
M="python3 -I $HERE/measure.py --runs ${RUNS:-5}"
STAGES="${STAGES:-startup kernels projects small medium large}"
mkdir -p "$B"
log_load() { echo "== $1 $(date -Is) load: $(cut -d' ' -f1-3 /proc/loadavg)"; "$HOME/src/frog-work/bin/work" queue 2>/dev/null | head -1 || true; }

for stage in $STAGES; do
  log_load "begin $stage"
  case "$stage" in
    startup) $M startup ;;
    kernels)
      K="$REPO/Tools/FrogletBenchmarks/Suite/Kernels"
      mkdir -p "$B/kernels"
      for k in calls dispatch ecs map-int map-string objects persistent-list persistent-map record-list set-int slot-map sort strings; do
        { printf 'Int iterationCount = 1;\n'; cat "$K/$k.flet"; } > "$B/kernels/$k.flet"
        $M froglet "$B/kernels/$k.flet" --label "kernel-$k" --no-run
        if [[ -f "$B/emitted-c/kernel-$k/froglet-rt.h" ]]; then inc="$B/emitted-c/kernel-$k"; else inc="$B/emitted-c/kernel-calls"; fi
        $M cc "$K/$k.c" --label "kernel-$k" --include "$inc"
        git -C "$REPO" show "${RUST_KERNELS_REF:-perf/bench-rust}:Tools/FrogletBenchmarks/Suite/Kernels/$k.rs" > "$B/kernels/$k.rs" \
          && $M rustc "$B/kernels/$k.rs" --label "kernel-$k"
      done
      for k in calls sort map-int; do $M go "$HERE/go-kernels/$k" --label "kernel-$k"; done
      ;;
    projects)
      $M froglet "$REPO/Examples/Froglet/hello.flet" --label hello --entry-function ""
      $M froglet "$REPO/Examples/Froglet/ecs/main.flet" --label ecs --no-run
      # paged_list's tests with their four dependencies installed from a private folder registry (run-tests.sh).
      rm -rf "$B/paged"; mkdir -p "$B/paged"
      kept=$(TMPDIR="$B/paged" KEEP=1 "$REPO/Packages/run-tests.sh" none 2>&1 | sed -n 's/^kept: //p')
      echo "paged packages in $kept"
      $M froglet "$kept/paged_list/paged_list_test.flet" --label paged_list --no-run
      ;;
    small|medium|large)
      case "$stage" in small) n=5 f=10 ;; medium) n=25 f=20 ;; large) n=200 f=25 ;; esac
      python3 -I "$HERE/generate.py" "$B/gen-$stage" --modules $n --functions $f
      $M gen "$B/gen-$stage" --label "gen-$stage" ${LANGS:+--langs $LANGS}
      ;;
  esac
  log_load "end $stage"
done
