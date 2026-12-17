#!/usr/bin/env bash
# The repair box for screens: every first answer of a model goes through `frog fix` (certain repairs only, the
# default) before anything else, with no second model call. For each task of <attempts folder> (one folder per task,
# holding t1-r1.fletx, the layout the evals tool stores), the answer is copied as app.fletx beside the task's given
# files (<suite folder>/tasks/<task>/given/, such as app.moss) into <work>/fixed/<task>/, the frog written in Froglet
# runs `frog fix` then `frog check --format agent` on it, and the result is left there. Nothing is graded and no
# browser is opened. The CLI runs hosted on the C# frog's IL tier, one process for the whole folder, as Fix.sh does.
#
#   Tools/FrogCliSelfHost/tests/ScreenBox.sh <C# frog> <work folder> <attempts folder> <suite folder>
#
# Prints one line per task: the id, `unchanged` or `fixed`, the codes repaired (or -), and `clean` when frog check is
# then clean, else the first code left; then `N of M answers changed, K check clean after frog fix`. The same rows are
# written to <work>/box.tsv. <work folder> must be new or empty. Exit 0 when the box ran (whatever the answers are).
set -u
usage="usage: ScreenBox.sh <C# frog> <work folder> <attempts folder> <suite folder>"
csfrog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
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

# The CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does (as in Fix.sh).
src=$work/src
mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir" "$work/fixed" "$work/home"
for d in "$root"/Tools/FletSelfHost/*/; do
    case $(basename "$d") in build|bin|obj|tests) ;; *) cp -R "$d" "$src/" ;; esac
done
cp "$root"/Tools/FletSelfHost/CompileDriver.flet "$root"/Tools/FletSelfHost/Driver.flet "$src/"
cp "$root"/Tools/Ccmel/src/Ccmel/ByteSink.flet "$root"/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet "$src/Ccmel/"
cp "$root"/Tools/Ccmel/src/Host/Numbers.flet "$src/Host/"
for f in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
        "$root/Tools/FletLlvm/$f" > "$src/Llvm/$f"
done
cp -R "$root"/Tools/FrogCliSelfHost/src/* "$src/"
rm -f "$src/Bench.flet"
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD\n    capability fs "\/"/' "$src/project.pad"

# One program: for each task, fix then check, each announced on both streams.
tasks=()
{
    echo 'import Cli.Commands.{runCli};'
    echo 'include std.cli as cli;'
    for d in "$attempts"/*/; do
        task=$(basename "$d")
        [ -f "$d/t1-r1.fletx" ] || continue
        tasks+=("$task")
        mkdir -p "$work/fixed/$task"
        if [ -d "$suite/tasks/$task/given" ]; then cp -R "$suite/tasks/$task/given/." "$work/fixed/$task/"; fi
        cp "$d/t1-r1.fletx" "$work/fixed/$task/app.fletx"
        cp "$d/t1-r1.fletx" "$work/fixed/$task/.answer.fletx"
        echo "print(\"=== fix $task\"); cli.eprint(\"=== fix $task\");"
        echo "print(\"exit \${runCli([\"fix\", \"$work/fixed/$task/app.fletx\"])}\");"
        echo "print(\"=== check $task\"); cli.eprint(\"=== check $task\");"
        echo "runCli([\"check\", \"--format\", \"agent\", \"$work/fixed/$task/app.fletx\"]);"
    done
    echo 'print("=== end"); cli.eprint("=== end");'
} > "$src/screen_box.flet"
(cd "$src" && USERPROFILE="$work/home" HOME="$work/home" timeout 660 "$csfrog" run --il screen_box.flet > "$work/run.out" 2> "$work/run.err")
grep -q '^=== end$' "$work/run.out" || { echo "the hosted frog did not finish: $work/run.out" >&2; tail -5 "$work/run.err" >&2; exit 1; }

section() { awk -v s="=== $2 $3" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$1"; }
printf 'task\tresult\trepaired\tcheck\n' > "$work/box.tsv"
total=0; changed=0; clean=0
for task in "${tasks[@]}"; do
    total=$((total + 1))
    dir=$work/fixed/$task
    section "$work/run.out" fix "$task" > "$dir/.fix.txt"
    { section "$work/run.out" check "$task"; section "$work/run.err" check "$task"; } > "$dir/.check.txt"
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
