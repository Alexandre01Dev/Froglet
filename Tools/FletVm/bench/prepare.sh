#!/usr/bin/env bash
# Writes the programs FletVm's speed bench runs into $1 (default /h/fvm-perf/programs): every kernel of
# Tools/FrogletBenchmarks/Suite/Kernels at the suite's iteration count (iterations.tsv), plus bench/mixed.flet.
# On the historical tag, FletVmSpeedBenchTests (FLETVM_BENCH_DIR) compiles each to .fletbc and times the C# machine, and run.sh times
# FletVm natively on the same bytes.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
out="${1:-/h/fvm-perf/programs}"
mkdir -p "$out"
while read -r name count; do
    src="$repo/Tools/FrogletBenchmarks/Suite/Kernels/$name.flet"
    [[ -f "$src" ]] || continue
    { echo "Int iterationCount = $count;"; cat "$src"; echo; echo 'print(checksum);'; } > "$out/$name.flet"
done < "$here/iterations.tsv"
cp "$here/mixed.flet" "$out/mixed.flet"
ls "$out"/*.flet | wc -l
