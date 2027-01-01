#!/usr/bin/env bash
# The repair box for screens: every first answer of a model goes through `frog fix` (certain repairs only, the
# default) before anything else, with no second model call. For each task of <attempts folder> (one folder per task,
# holding t1-r1.fletx, the layout the evals tool stores), the answer is copied as app.fletx beside the task's given
# files (<suite folder>/tasks/<task>/given/, such as app.moss) into <work>/fixed/<task>/, the frog written in Froglet
# runs `frog fix` then `frog check --format agent` on it, and the result is left there. Nothing is graded and no
# browser is opened.
#
#   Tools/FrogCliSelfHost/tests/ScreenBox.sh <native frog> <work folder> <attempts folder> <suite folder>
#
# Prints one line per task: the id, `unchanged` or `fixed`, the codes repaired (or -), and `clean` when frog check is
# then clean, else the first code left; then `N of M answers changed, K check clean after frog fix`. The same rows are
# written to <work>/box.tsv. <work folder> must be new or empty. Exit 0 when the box ran (whatever the answers are).
set -u
usage="usage: ScreenBox.sh <native frog> <work folder> <attempts folder> <suite folder>"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
work=${2:?$usage}
attempts=$(cd "${3:?$usage}" && pwd)
suite=$(cd "${4:?$usage}" && pwd)
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "ScreenBox.sh: $work is not empty" >&2
    exit 2
fi
start=$(date +%s)

mkdir -p "$work/fixed" "$work/home"
# For each task, fix then check.
tasks=()
for d in "$attempts"/*/; do
    task=$(basename "$d")
    [ -f "$d/t1-r1.fletx" ] || continue
    tasks+=("$task")
    mkdir -p "$work/fixed/$task"
    if [ -d "$suite/tasks/$task/given" ]; then cp -R "$suite/tasks/$task/given/." "$work/fixed/$task/"; fi
    cp "$d/t1-r1.fletx" "$work/fixed/$task/app.fletx"
    cp "$d/t1-r1.fletx" "$work/fixed/$task/.answer.fletx"
    printf 'fix %s|"fix", "%s"\n' "$task" "$work/fixed/$task/app.fletx"
    printf 'check %s|"check", "--no-fix", "--format", "agent", "%s"\n' "$task" "$work/fixed/$task/app.fletx"
done > "$work/calls"
[ "${#tasks[@]}" -gt 0 ] || { echo "$attempts has no folder with a t1-r1.fletx" >&2; exit 2; }
(cd "$work" && FROG_REPO_ROOT="$root" USERPROFILE="$work/home" HOME="$work/home" python3 "$root/Tools/FrogCliSelfHost/tests/native_calls.py" "$frog" "$work/calls" > "$work/run.out")

section() { awk -v s="=== $2 $3" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$1"; }
printf 'task\tresult\trepaired\tcheck\n' > "$work/box.tsv"
total=0; changed=0; clean=0
for task in "${tasks[@]}"; do
    total=$((total + 1))
    dir=$work/fixed/$task
    section "$work/run.out" fix "$task" > "$dir/.fix.txt"
    section "$work/run.out" check "$task" > "$dir/.check.txt"
    result=unchanged
    if ! cmp -s "$dir/app.fletx" "$dir/.answer.fletx"; then result=fixed; changed=$((changed + 1)); fi
    codes=$(grep -oE '^fixed [^ ]+:[0-9]+ [A-Z0-9]+' "$dir/.fix.txt" | awk '{print $3}' | sort -u | paste -sd, -)
    [ -n "$codes" ] || codes=-
    if grep -q '^OK ' "$dir/.check.txt"; then
        state=clean; clean=$((clean + 1))
    else
        state=$(grep -oE '^[^ ]+:[0-9]+:[0-9]+ [A-Z]+[0-9]+' "$dir/.check.txt" | head -1 | awk '{print $2}')
        [ -n "$state" ] || state=failed
        state="left $state"
    fi
    printf '%s %s %s %s\n' "$task" "$result" "$codes" "$state"
    printf '%s\t%s\t%s\t%s\n' "$task" "$result" "$codes" "$state" >> "$work/box.tsv"
done
echo "$changed of $total answers changed, $clean check clean after frog fix"
echo "$changed of $total answers changed, $clean check clean after frog fix ($(( $(date +%s) - start )) s)" >> "$work/box.tsv"
