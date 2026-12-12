#!/usr/bin/env bash
# Times FletVm natively against the C# machine on the bench programs (README.md).
#   bash Tools/FletVm/bench/run.sh <fletvm binary> [programs folder] [repeats]
# Needs prepare.sh, then FletVmSpeedBenchTests with FLETVM_BENCH_DIR set (writes name.fletbc, name.expected and
# name.csvm.txt, the C# machine's times). FletVm executes each program `repeats` times (default 7) in one process;
# the first two are warm-ups, as the C# side's. A row whose output differs from the C# machine's says so.
# FLETVM_BENCH_ONLY / FLETVM_BENCH_SKIP: a regex of the program names to keep / to leave out.
# Prints one row a program: medians in ms, FletVm/C# (below 1 is faster), then the geometric mean.
set -uo pipefail
vm="$1"; dir="${2:-$HOME/fvm/programs}"; repeats="${3:-7}"
median() { sort -g | awk '{a[NR]=$1} END {if (NR==0) print "nan"; else if (NR%2) print a[(NR+1)/2]; else print (a[NR/2]+a[NR/2+1])/2}'; }
printf "%-16s %10s %10s %8s\n" program "C# VM ms" "FletVm ms" ratio
logsum=0; n=0
for bc in "$dir"/*.fletbc; do
    name=$(basename "$bc" .fletbc)
    [[ -f "$dir/$name.csvm.txt" ]] || continue
    [[ -n "${FLETVM_BENCH_SKIP:-}" && "$name" =~ ^(${FLETVM_BENCH_SKIP})$ ]] && continue
    [[ -n "${FLETVM_BENCH_ONLY:-}" && ! "$name" =~ ^(${FLETVM_BENCH_ONLY})$ ]] && continue
    out=$(FLETVM_FILE="$bc" FLETVM_REPEAT="$repeats" "$vm" 2>&1)
    fvm=$(grep '^#fletvm-time ' <<<"$out" | tail -n +3 | cut -d' ' -f2 | median)
    cs=$(median < "$dir/$name.csvm.txt")
    # Each execution prints the program's lines once: the first execution's must be the C# machine's.
    printed=$(grep -v '^#fletvm-time ' <<<"$out")
    expected=$(cat "$dir/$name.expected")
    lines=$(wc -l < "$dir/$name.expected")
    mark=""
    [[ "$(head -n "$lines" <<<"$printed")" == "$expected" ]] || mark="  OUTPUT DIFFERS"
    grep -q '^#fletvm-error' <<<"$out" && mark="  $(grep -m1 '^#fletvm-error' <<<"$out")"
    ratio=$(awk -v a="$fvm" -v b="$cs" 'BEGIN{ if (b>0 && a>0) printf "%.2f", a/b; else print "nan" }')
    printf "%-16s %10.1f %10.1f %8s%s\n" "$name" "$cs" "$fvm" "$ratio" "$mark"
    if [[ "$ratio" != nan && -z "$mark" ]]; then logsum=$(awk -v s="$logsum" -v r="$ratio" 'BEGIN{print s+log(r)}'); n=$((n+1)); fi
done
awk -v s="$logsum" -v n="$n" 'BEGIN{ if (n>0) printf "geometric mean FletVm/C# VM over %d programs: %.3f\n", n, exp(s/n) }'
