#!/usr/bin/env bash
# Native FletVm against the C# machine on the whole corpus (README.md):
#   bash Tools/FletVm/bench/parity.sh <fletvm binary> [corpus folder]
# The folder holds id.fletbc and id.expected for every corpus program, written by FletVmSpeedBenchTests with
# FLETVM_CORPUS_DIR set: what the C# machine printed, then `#fletvm-error CODE: message` if it failed. Programs that use
# what FletVm refuses (workers) end with a FLETVM refusal instead, as FletVmParityTests expects. Prints the programs
# whose output differs and a count; exits 1 if any differs.
set -uo pipefail
vm="$1"; dir="${2:-$HOME/fvm/corpus}"
same=0; differ=0; refused=0
for bc in "$dir"/*.fletbc; do
    id=$(basename "$bc" .fletbc)
    # FletVm writes a failure as `frog run --vm` does, "error CODE: message" as the last line, on the error output;
    # the corpus files hold it as Driver.flet's line.
    actual=$(cd "$dir" && FLETVM_FILE="$bc" timeout 120 "$vm" 2>&1 | sed '$ s/^error \([^ :]*\): /#fletvm-error \1: /')
    expected=$(cat "$dir/$id.expected")
    if [[ "$actual" == "$expected" ]]; then
        same=$((same+1))
    elif grep -q '^#fletvm-error FLETVM' <<<"$actual" && [[ "$id" =~ ^(example-workers-move|workers-channels)$ ]]; then
        refused=$((refused+1))
    else
        differ=$((differ+1))
        echo "DIFFERS: $id"
        diff <(echo "$expected") <(echo "$actual") | head -6
    fi
done
echo "parity: $same identical, $refused refused as expected, $differ different"
[[ "$differ" -eq 0 ]]
