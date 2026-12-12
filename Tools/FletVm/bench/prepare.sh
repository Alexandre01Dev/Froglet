#!/usr/bin/env bash
# Writes the programs FletVm's speed bench runs into $1 (default /h/fvm-perf/programs): every kernel of
# Tools/FrogletBenchmarks/Suite/Kernels at the suite's iteration count (KernelCatalog.cs), plus bench/mixed.flet.
# Then: FletVmSpeedBenchTests (FLETVM_BENCH_DIR) compiles each to .fletbc and times the C# machine, and run.sh times
# FletVm natively on the same bytes.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
out="${1:-/h/fvm-perf/programs}"
mkdir -p "$out"
catalog="$repo/Tools/FrogletBenchmarks/Suite/KernelCatalog.cs"
awk '/^ +"[a-z-]+", [A-Za-z]+Aspect,/{match($0,/"[a-z-]+"/);name=substr($0,RSTART+1,RLENGTH-2)}
     /SuiteIterations: *[0-9_]+\)/ || /^ +[0-9_]+\),? *$/{ if(name!=""){match($0,/[0-9][0-9_]*/);n=substr($0,RSTART,RLENGTH);gsub("_","",n);print name, n;name=""}}' \
    "$catalog" | while read -r name count; do
    src="$repo/Tools/FrogletBenchmarks/Suite/Kernels/$name.flet"
    [[ -f "$src" ]] || continue
    { echo "Int iterationCount = $count;"; cat "$src"; echo; echo 'print(checksum);'; } > "$out/$name.flet"
done
cp "$here/mixed.flet" "$out/mixed.flet"
ls "$out"/*.flet | wc -l
