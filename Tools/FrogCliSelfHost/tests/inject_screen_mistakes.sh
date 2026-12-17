#!/usr/bin/env bash
# Builds a fake attempts folder for ScreenBox.sh from the reference solutions of the suites froglet-screens and
# froglet-screens-2 (branch feat/evals, tasks/<task>/solution.fletx): one mistake of HANDOVER-p3-screen-checks.md
# injected into each screen, written as <out>/<suite>/<task>/t1-r1.fletx (one attempts folder per suite, in the layout
# the evals tool stores). No model answer is read. The mistake of each task is in the table below; a substitution that changes nothing stops the script.
#
#   Tools/FrogCliSelfHost/tests/inject_screen_mistakes.sh <froglet-evals worktree> <out folder>
#
# Then, for each suite: ScreenBox.sh <C# frog> <work> <out folder>/<suite> <suites>/<suite>, and
# compare_screen_box.sh <work> <suites>/<suite> compares each repaired screen with its solution.
set -eu
evals=$(cd "${1:?usage: inject_screen_mistakes.sh <froglet-evals worktree> <out folder>}" && pwd)
out=${2:?usage: inject_screen_mistakes.sh <froglet-evals worktree> <out folder>}
mkdir -p "$out"
suites=$evals/Tools/FrogletEvals/suites

# task | suite | what is injected | perl substitution (applied once, to the whole file)
table='input-form-required|froglet-screens|an enum option without its enum|s/tone: MessageTone\.ok\)/tone: ok)/
input-shout-echo|froglet-screens|toUpperCase for toUpper|s/text\.toUpper\(\)/text.toUpperCase()/
list-add-remove|froglet-screens|a list joined with +|s/items = appended\(items, (Item\(id: nextId, text: text\))\);/items = items + [$1];/
list-filter-search|froglet-screens|toLowerCase for toLower|s/f\.toLower\(\)\.contains/f.toLowerCase().contains/
state-like-button|froglet-screens|markup with no return|s/    return <div class=\{s\.card\}>/    <div class={s.card}>/
state-stepper-bounds|froglet-screens|return, a line break, then the markup|s/    return <div class=\{s\.row\}>/    return\n    <div class={s.row}>/
state-three-tabs|froglet-screens|MouseEvent for Event|s/fun\(e: Event\) \{ current = 1; \}/fun(e: MouseEvent) { current = 1; }/
state-toggle-panel|froglet-screens|the ?: operator|s/\{if \(open\) "Hide details" else "Show details"\}/{open ? "Hide details" : "Show details"}/
input-enter-escape|froglet-screens-2|KeyboardEvent for Event|s/onKeyDown=\{fun\(e: Event\)/onKeyDown={fun(e: KeyboardEvent)/
input-limit-counter|froglet-screens-2|size for length|s/20 - text\.length/20 - text.size/
input-plan-select|froglet-screens-2|App without export|s/^export fun App/fun App/m
list-move-rows|froglet-screens-2|a component with no return|s/    return <li class=\{s\.row\}>/    <li class={s.row}>/
list-sort-toggle|froglet-screens-2|the ?: operator in a derived|s/derived label = if \(up\) "Sort Z to A" else "Sort A to Z";/derived label = up ? "Sort Z to A" : "Sort A to Z";/
state-accordion|froglet-screens-2|the ?: operator in a listener|s/open = if \(open == 1\) 0 else 1;/open = open == 1 ? 0 : 1;/
state-checklist-done|froglet-screens-2|three ?: operators on one line|s/\(if \((one|two|three)\) 1 else 0\)/($1 ? 1 : 0)/g
state-size-preview|froglet-screens-2|PointerEvent for Event|s/fun\(e: Event\) \{ size = PreviewSize\.small; \}/fun(e: PointerEvent) { size = PreviewSize.small; }/'

printf '%s\n' "$table" | while IFS='|' read -r task suite what expr; do
    from=$suites/$suite/tasks/$task/solution.fletx
    [ -f "$from" ] || { echo "no solution: $from" >&2; exit 1; }
    mkdir -p "$out/$suite/$task"
    cp "$from" "$out/$suite/$task/t1-r1.fletx"
    perl -0pi -e "$expr" "$out/$suite/$task/t1-r1.fletx"
    if cmp -s "$from" "$out/$suite/$task/t1-r1.fletx"; then echo "the substitution of $task changed nothing" >&2; exit 1; fi
    printf '%s\t%s\t%s\n' "$task" "$suite" "$what"
done
