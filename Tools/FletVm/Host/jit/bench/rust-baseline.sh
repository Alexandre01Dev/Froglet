#!/usr/bin/env bash
# rust-baseline.sh <programs folder> [repeats=7] [out.tsv]: the suite's Rust kernels (Tools/FrogletBenchmarks/Suite/
# Kernels/<name>.rs) built twice, by rustc's LLVM backend (-O) and by its Cranelift backend (nightly,
# -Zcodegen-backend=cranelift, -O), with overflow checks on as Froglet's arithmetic is checked. Each runs the kernel
# with the iteration count of <programs folder>/<name>.flet `repeats` times and prints the median of the runs after
# the first two, in ms, as FletVm's bench does. Needs `rustup component add rustc-codegen-cranelift-preview
# --toolchain nightly`. FVX_ONLY: a regex of kernel names.
set -uo pipefail
dir=$1; repeats=${2:-7}; out=${3:-/dev/stdout}
here=$(cd "$(dirname "$0")" && pwd)
kernels=$(cd "$here/../../../../FrogletBenchmarks/Suite/Kernels" && pwd)
# FVX_KEEP=<folder>: build there and keep the binaries (<name>-llvm, <name>-cl), for compare.sh.
if [[ -n "${FVX_KEEP:-}" ]]; then
  work=$FVX_KEEP; mkdir -p "$work"
else
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
fi
median() { sort -g | awk '{a[NR]=$1} END {if (NR==0) print "nan"; else if (NR%2) print a[(NR+1)/2]; else print (a[NR/2]+a[NR/2+1])/2}'; }
printf "kernel\tllvm_ms\tcranelift_ms\tchecksum\n" > "$out"
for rs in "$kernels"/*.rs; do
  name=$(basename "$rs" .rs)
  [[ -n "${FVX_ONLY:-}" && ! "$name" =~ ^(${FVX_ONLY})$ ]] && continue
  [[ -f "$dir/$name.flet" ]] || continue
  n=$(grep -m1 -oE 'iterationCount = [0-9]+' "$dir/$name.flet" | grep -oE '[0-9]+$')
  [[ -n "$n" ]] || continue
  {
    echo "mod k { include!(\"$rs\"); }"
    cat <<EOF
fn main() {
    let n: i64 = std::hint::black_box($n);
    let mut sum = 0i64;
    for _ in 0..$repeats {
        let t = std::time::Instant::now();
        let r = k::kernel(std::hint::black_box(n));
        let ms = t.elapsed().as_secs_f64() * 1000.0;
        sum = sum.wrapping_add(r);
        println!("#time {ms}");
        println!("#checksum {r}");
    }
    std::hint::black_box(sum);
}
EOF
  } > "$work/$name.rs"
  rustc -O -C overflow-checks=on --edition 2021 -A warnings "$work/$name.rs" -o "$work/$name-llvm" 2> "$work/$name-llvm.log" || { echo "$name: llvm build failed" >&2; continue; }
  rustc +nightly -Zcodegen-backend=cranelift -O -C overflow-checks=on --edition 2021 -A warnings "$work/$name.rs" -o "$work/$name-cl" 2> "$work/$name-cl.log" || { echo "$name: cranelift build failed" >&2; continue; }
  llvm=$("$work/$name-llvm" | grep '^#time' | tail -n +3 | cut -d' ' -f2 | median)
  cl=$("$work/$name-cl" | grep '^#time' | tail -n +3 | cut -d' ' -f2 | median)
  sum=$("$work/$name-llvm" | awk '/^#checksum/ && s == "" {s = $2} END {print s}')
  printf "%s\t%s\t%s\t%s\n" "$name" "$llvm" "$cl" "$sum" >> "$out"
done
