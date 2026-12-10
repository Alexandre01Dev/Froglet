#!/usr/bin/env bash
# CCMEL's benchmark in resumable steps (README.md). Each step writes $out/steps/<step>.done when it succeeds, so running
# this again starts at the first step not done; $out/status says which step runs, since when, and how the last ended.
# Meant to run detached: nohup bash Tools/Ccmel/bench/bench.sh > H:/ccmel-bench/bench.log 2>&1 &
#
#   1-suite     Tools/FrogletBenchmarks --kernel all: C#, the C# VM, IL, native C (-std=c11 -O2), hand-written C/Rust/C++
#   2-fletvm    FletVm built natively in frog's release profile (-std=c11 -O2), copied to $out/fletvm.exe
#   3-ccmel     run.ps1: CCMEL on FletVm compiles every kernel, the C# compiler writes the same, FletVm runs CCMEL's bytes
#   4-native    CCMEL compiled by the C backend (frog run --native) compiles itself once: its time, or what it refuses
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
out="${CCMEL_BENCH_OUT:-/h/ccmel-bench}"
frog="$repo/Tools/FrogCli/bin/Release/net10.0/frog.exe"
mkdir -p "$out/steps"
export TMP="$(cygpath -w "$out")\\tmp" TEMP="$(cygpath -w "$out")\\tmp"
mkdir -p "$out/tmp"

step() {
    local name="$1"; shift
    if [[ -f "$out/steps/$name.done" ]]; then echo "· $name: done before"; return 0; fi
    echo "step=$name start=$(date -Is)" > "$out/status"
    echo "· $name ($(date +%T))"
    local start=$(date +%s) code=0
    "$@" || code=$?
    if [[ "$code" -eq 0 ]]; then
        echo "$(( $(date +%s) - start )) s" > "$out/steps/$name.done"
        echo "step=$name end=$(date -Is) exit=0 seconds=$(( $(date +%s) - start ))" >> "$out/status.history"
        return 0
    fi
    echo "step=$name end=$(date -Is) exit=$code" | tee -a "$out/status.history" > "$out/status"
    exit "$code"
}

# The suite calls clang, rustc and clang++ itself: on Windows they need the MSVC environment, which slice.ps1 loads
# (vcvars64.bat run from Git Bash's cmd.exe leaves INCLUDE empty on this machine). The full settings: 3 runs of 3
# warm-ups and 7 samples, every kernel, hand-written C, Rust and C++ included.
suite() {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$here/slice.ps1")" all \
        -Out "$(cygpath -w "$out")" -Runs 3 -Warmups 3 -Repeats 7
}

fletvm() {
    (cd "$repo/Tools/FletVm" && env -u FLETVM_FILE "$frog" run --native main.flet) 2>&1 | tail -3
    local binary
    binary=$(ls -t "$HOME"/.frog/cache/native/*/*.exe 2>/dev/null | head -1)
    [[ -n "$binary" ]] || { echo "no native FletVm in the cache"; return 1; }
    cp "$binary" "$out/fletvm.exe"
    "$out/fletvm.exe" | grep -q "FLETVM_FILE is not set" || { echo "$binary is not FletVm"; return 1; }
    echo "FletVm: $binary"
}

ccmel() {
    local stage="$repo/Tools/Ccmel/build/src/out/stage3.fletbc"
    [[ -f "$stage" ]] || stage="$repo/Tools/Ccmel/build/src/out/stage2.fletbc"
    cp "$stage" "$out/ccmel.fletbc"
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$here/run.ps1")" \
        -FletVm "$(cygpath -w "$out/fletvm.exe")" -Ccmel "$(cygpath -m "$out/ccmel.fletbc")" -Work "$(cygpath -w "$out")"
}

native() {
    local src="$repo/Tools/Ccmel/build/src"
    local log="$out/ccmel-native.log"
    local start=$(date +%s)
    (cd "$src" && CCMEL_IN="$(cygpath -m "$src/main.flet")" CCMEL_OUT="$(cygpath -m "$out/ccmel-native.fletbc")" \
        CCMEL_SURFACE="$(cygpath -m "$src/host-surface.txt")" CCMEL_CWD="$(cygpath -m "$src")" \
        timeout 3600 "$frog" run --native main.flet) > "$log" 2>&1
    local code=$?
    echo "exit=$code seconds=$(( $(date +%s) - start ))" >> "$log"
    if [[ -f "$out/ccmel-native.fletbc" ]] && cmp -s "$out/ccmel-native.fletbc" "$src/out/stage2.fletbc"; then
        echo "identical to stage2" >> "$log"
    fi
    return 0
}

step 1-suite suite
step 2-fletvm fletvm
step 3-ccmel ccmel
step 4-native native
echo "step=all end=$(date -Is) exit=0" > "$out/status"
echo "· all steps done"
