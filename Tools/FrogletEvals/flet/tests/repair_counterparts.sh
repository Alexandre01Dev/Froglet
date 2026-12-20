#!/usr/bin/env bash
# The rows of tests/repair/counterparts.tsv against frog fix of FIX_FROG: the form of each C# rule
# (tests/repair/forms/<rule>.flet, a program written for this check) goes through frog fix, in a copy. A certain row
# holds when frog fix applies the rule the row names, a to-check row when frog fix proposes that rule and applies
# nothing, a none row when frog fix finds nothing to fix. Last line: "<rows that hold> of <rows>".
#   FIX_FROG  the Froglet-written frog (required, an absolute path)
#   FIX_ROOT  the checkout it reads its runtime from (default: this repository)
#   FIX_TARGET  bytecode (default, as the box of `frog-evals repair`: frog fix --bytecode) or native
source "$(dirname "$0")/common.sh"
: "${FIX_FROG:?FIX_FROG must name the Froglet-written frog}"
FIX_ROOT="${FIX_ROOT:-$REPO}"
target_flag=()
if [ "${FIX_TARGET:-bytecode}" = bytecode ]; then target_flag=(--bytecode); fi
pass=0
total=0
mkdir -p "$TEST_WORK/home"

while IFS=$'\t' read -r rule fix level why; do
    case "$rule" in ''|'#'*) continue ;; esac
    total=$((total + 1))
    folder="$TEST_WORK/forms/$rule"
    mkdir -p "$folder"
    cp "$TESTS/repair/forms/$rule.flet" "$folder/candidate.flet"
    (cd "$folder" && HOME="$TEST_WORK/home" FROG_REPO_ROOT="$FIX_ROOT" FROG_JOBS=1 timeout 60 "$FIX_FROG" fix candidate.flet \
        "${target_flag[@]}" --report report.json > fix.out 2>&1)
    case "$level" in
        certain) jq -e --arg r "$fix" 'any(.[]; .status == "applied" and .rule == $r)' "$folder/report.json" > /dev/null 2>&1 ;;
        to-check) jq -e --arg r "$fix" 'any(.[]; .status == "to-check" and .rule == $r) and (any(.[]; .status == "applied") | not)' \
            "$folder/report.json" > /dev/null 2>&1 ;;
        none) grep -q "^nothing to fix" "$folder/fix.out" && jq -e 'length == 0' "$folder/report.json" > /dev/null 2>&1 ;;
        *) false ;;
    esac
    if [ $? -eq 0 ]; then
        pass=$((pass + 1)); echo "  $rule: $level${fix:+ ($fix)}" | sed 's/ (-)$//'
    else
        echo "  $rule: NOT $level ($folder/fix.out)"
    fi
done < "$TESTS/repair/counterparts.tsv"
echo "work: $TEST_WORK"
echo "$pass of $total"
