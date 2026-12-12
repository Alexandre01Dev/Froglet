#!/usr/bin/env bash
# compare.sh <fletvm binary> <rust folder> <programs folder> [rounds=5]: FletVm (FLETVM_TIER as the caller sets it,
# the JIT on) against the Rust kernels that `FVX_KEEP=<rust folder> rust-baseline.sh` built, interleaved round by
# round so that a loaded machine slows every column alike. Each run repeats the kernel 5 times and keeps the median of
# the last three; the table holds the median of the rounds, in ms. FVX_ONLY: a regex of kernel names.
set -uo pipefail
vm=$1; rust=$2; dir=$3; rounds=${4:-5}
median() { sort -g | awk '{a[NR]=$1} END {if (NR==0) print "nan"; else if (NR%2) print a[(NR+1)/2]; else print (a[NR/2]+a[NR/2+1])/2}'; }
inner() { grep "^$1" | tail -n +3 | awk '{print $2}' | median; }
printf "%-12s %9s %9s %9s %9s %9s\n" kernel jit llvm cranelift "jit/llvm" "jit/cl"
for rs in "$rust"/*-llvm; do
  name=$(basename "$rs" -llvm)
  [[ -n "${FVX_ONLY:-}" && ! "$name" =~ ^(${FVX_ONLY})$ ]] && continue
  [[ -f "$dir/$name.fletbc" && -x "$rust/$name-cl" ]] || continue
  j=(); l=(); c=()
  for ((r = 0; r < rounds; r++)); do
    j+=("$(FLETVM_FILE=$dir/$name.fletbc FLETVM_REPEAT=5 timeout 300 "$vm" 2>&1 < /dev/null | inner '#fletvm-time ')")
    l+=("$("$rust/$name-llvm" | inner '#time ')")
    c+=("$("$rust/$name-cl" | inner '#time ')")
  done
  jm=$(printf "%s\n" "${j[@]}" | median); lm=$(printf "%s\n" "${l[@]}" | median); cm=$(printf "%s\n" "${c[@]}" | median)
  printf "%-12s %9.4f %9.4f %9.4f %9.2f %9.2f\n" "$name" "$jm" "$lm" "$cm" \
    "$(awk -v a=$jm -v b=$lm 'BEGIN{print a/b}')" "$(awk -v a=$jm -v b=$cm 'BEGIN{print a/b}')"
done
