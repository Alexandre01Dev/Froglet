#!/usr/bin/env bash
# Runs the frog written in Froglet hosted: `frog-hosted.sh <frog's arguments>` behaves as `frog <arguments>` would,
# with this repository's Tools/FletSelfHost and Tools/FrogCliSelfHost run by the C# frog's IL tier (as FirstUse.sh
# and Moss.sh run it). The output is the Froglet frog's; the exit code is what its runCli answered.
#
#   FROG_HOSTED_CSFROG   the C# frog that hosts it (default: ~/worktrees/p3-lookup/Tools/FrogCli/bin/Debug/net10.0/frog)
#   FROG_HOSTED_CACHE    where the assembled sources are kept between calls (default: /tmp/frog-hosted-<user>); they
#                        are assembled again when a .flet file of the repository is newer than them
#
# Each call compiles the frog's sources on the IL tier first: 80 to 110 s on the agents machine. With
# FROG_SCREEN_FROG=<this script>, Tools/FrogletEvals/scripts/screen_grade.py builds screens with this frog (past its
# 60 s build limit: see tests/Page.sh). `frog-hosted.sh --batch <file>` runs many commands in one hosted frog.
set -u
root=$(cd "$(dirname "$0")/../../.." && pwd)
csfrog=${FROG_HOSTED_CSFROG:-$HOME/worktrees/p3-lookup/Tools/FrogCli/bin/Debug/net10.0/frog}
cache=${FROG_HOSTED_CACHE:-/tmp/frog-hosted-$(id -un)}
src=$cache/src
stamp=$cache/assembled
newest=$(find "$root/Tools/FletSelfHost" "$root/Tools/FrogCliSelfHost/src" "$root/Tools/Ccmel/src" "$root/Tools/FletLlvm" \
    -name '*.flet' -newer "$stamp" -print -quit 2>/dev/null)
if [ ! -f "$stamp" ] || [ -n "$newest" ]; then
    mkdir -p "$cache"
    rm -rf "$src.new"
    mkdir -p "$src.new/Ccmel" "$src.new/Llvm/Bytecode" "$src.new/Llvm/Ir"
    for d in "$root"/Tools/FletSelfHost/*/; do
        case $(basename "$d") in build|bin|obj) ;; *) cp -R "$d" "$src.new/" ;; esac
    done
    cp "$root"/Tools/FletSelfHost/CompileDriver.flet "$root"/Tools/FletSelfHost/Driver.flet "$src.new/"
    cp "$root"/Tools/Ccmel/src/Ccmel/ByteSink.flet "$root"/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet "$src.new/Ccmel/"
    cp "$root"/Tools/Ccmel/src/Host/Numbers.flet "$src.new/Host/"
    for f in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
        sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
            "$root/Tools/FletLlvm/$f" > "$src.new/Llvm/$f"
    done
    cp -R "$root"/Tools/FrogCliSelfHost/src/* "$src.new/"
    rm -f "$src.new/Bench.flet"
    sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD\n    capability fs "\/"/' "$src.new/project.pad"
    rm -rf "$src"
    mv "$src.new" "$src"
    touch "$stamp"
fi

# The boot program: the arguments as Froglet strings, the exit code on a last line of its own.
boot=$(mktemp "$src/hosted_boot_XXXXXX")
mv "$boot" "$boot.flet"
boot=$boot.flet
quote() { printf '"%s"' "$(printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/\$/\\$/g')"; }
arglist() { local sep='' a; printf '['; for a in "$@"; do printf '%s%s' "$sep" "$(quote "$a")"; sep=', '; done; printf ']'; }

if [ "${1:-}" = "--batch" ]; then
    # --batch <file>: one frog command per line, its arguments separated by tabs (paths absolute), all run by one
    # hosted frog, so that its sources are compiled once. Each command's output follows a line
    # "frog-hosted-run <n>" and ends with "frog-hosted-exit <n> <code>"; the exit code is 0.
    batch=${2:?--batch needs a file}
    {
        echo 'import Cli.Commands.{runCli};'
        echo 'List<List<String>> hostedRuns = [];'
        while IFS= read -r line || [ -n "$line" ]; do
            [ -z "$line" ] && continue
            IFS=$'\t' read -r -a fields <<< "$line"
            echo "hostedRuns.add($(arglist "${fields[@]}"));"
        done < "$batch"
        echo 'for (i in 0..hostedRuns.length) {'
        echo '    print("frog-hosted-run ${i}");'
        echo '    Int hostedCode = runCli(hostedRuns[i]);'
        echo '    print("frog-hosted-exit ${i} ${hostedCode}");'
        echo '}'
        echo 'print("frog-hosted-batch-done");'
    } > "$boot"
    caller=$PWD
    # The host's warnings about the frog's own sources come before "frog-hosted-run 0" and are dropped.
    (cd "$src" && FROG_CWD="$caller" "$csfrog" run --il "$(basename "$boot")" 2>&1 | sed -n '/^frog-hosted-run 0$/,$p')
    rm -f "$boot"
    exit 0
fi

{
    echo 'import Cli.Commands.{runCli};'
    echo "List<String> hostedArgs = $(arglist "$@");"
    echo 'Int hostedCode = runCli(hostedArgs);'
    echo 'print("frog-hosted-exit ${hostedCode}");'
} > "$boot"
log=$(mktemp)
caller=$PWD
(cd "$src" && FROG_CWD="$caller" "$csfrog" run --il "$(basename "$boot")" > "$log" 2> "$log.err")
status=$?
rm -f "$boot"
code=$(sed -n 's/^frog-hosted-exit \([0-9-]*\)$/\1/p' "$log" | tail -1)
grep -v '^frog-hosted-exit ' "$log"
# The host's warnings about the frog's own sources (a block each, up to a blank line) are not the frog's output.
awk '/^warning /{skip=1} skip&&/^$/{skip=0;next} !skip' "$log.err" >&2
rm -f "$log" "$log.err"
if [ -z "$code" ]; then
    echo "frog-hosted.sh: the hosted frog did not finish (the C# frog exited $status)" >&2
    exit 70
fi
exit "$code"
