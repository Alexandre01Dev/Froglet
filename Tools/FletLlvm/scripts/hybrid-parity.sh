#!/usr/bin/env bash
# Checks the hybrid mode's LLVM tier against the C: each program is built once with `frog run --native --llvm-jit`,
# then run three times from the same binary: the C only (FROGLET_HYBRID=off), the LLVM code wherever it compiles
# without a trial (FROGLET_HYBRID_LLVM=force), and the default (copy-and-patch and LLVM, kept when measured faster).
# Every run must print what the virtual machine prints, and the forced run must have served at least one function
# from LLVM code when FletLlvm compiled one.
#
#   bash Tools/FletLlvm/scripts/hybrid-parity.sh [program.flet ...]     (default: Examples/Froglet/hybrid/*.flet)
#
# Needs FROGLET_HYBRID_FLETVM, FROGLET_HYBRID_FLETLLVM (Docs/froglet/hybrid.md) and LLVM's library on the machine.
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
read -r -a frog <<< "${FROG:-frog}"
programs=("$@")
if [[ ${#programs[@]} -eq 0 ]]; then
    programs=("$repo"/Examples/Froglet/hybrid/*.flet)
fi

pass=0
fail=0
for program in "${programs[@]}"; do
    name="$(basename "$program" .flet)"
    folder="$(cd "$(dirname "$program")" && pwd)"
    file="$(basename "$program")"
    expected="$(cd "$folder" && "${frog[@]}" run "$file" --vm 2>/dev/null | tr -d '\r')"
    off="$(cd "$folder" && FROGLET_HYBRID=off "${frog[@]}" run --native --llvm-jit "$file" 2>/dev/null | tr -d '\r')"
    forced_log="$(mktemp)"
    forced="$(cd "$folder" && FROGLET_HYBRID_LLVM=force FROGLET_HYBRID_VERBOSE=1 \
        "${frog[@]}" run --native --llvm-jit "$file" 2>"$forced_log" | tr -d '\r')"
    served="$(grep -c 'LLVM (forced)' "$forced_log")"
    refused="$(grep -c 'LLVM did not' "$forced_log")"
    default="$(cd "$folder" && "${frog[@]}" run --native --llvm-jit "$file" 2>/dev/null | tr -d '\r')"
    if [[ -n "$expected" && "$off" == "$expected" && "$forced" == "$expected" && "$default" == "$expected" && "$refused" -eq 0 &&
        "$served" -gt 0 ]]; then
        echo "ok   $name ($served function(s) on LLVM code)"
        pass=$((pass + 1))
    else
        echo "FAIL $name: vm='$expected' off='$off' force='$forced' default='$default' llvm-served=$served refused=$refused"
        grep '#froglet' "$forced_log" | head -n 5
        fail=$((fail + 1))
    fi
    rm -f "$forced_log"
done
echo "$pass passed, $fail failed"
[[ $fail -eq 0 ]]
