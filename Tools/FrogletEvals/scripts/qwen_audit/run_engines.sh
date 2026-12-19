#!/usr/bin/env bash
# The qwen compiler audit, step 2: runs one Froglet program on every engine, each compile and each run inside the
# grader's sandbox (qa_sandbox.sh, a copy of Tools/FrogletEvals/grader/sandbox.sh that can allow more than one task
# and an unlimited address space, which dotnet, node, java and clang need), and writes one normalized result per
# engine: its standard output, then "[exit <status>]", then "[error <first FLET code of its error output>]".
#
#   run_engines.sh <program.flet> <job folder>
#
# Engines (files <job>/<engine>.txt and <engine>.cell, the cell being: ran | refused <code> | crashes <detail> | skipped):
#   csvm    the C# reference frog: frog run --vm
#   fletvm  the Froglet-written frog (build --bytecode), then FletVm (Tools/FletVm built natively by the C# frog)
#   llvm    the Froglet-written frog: build --native (FletLlvm, clang), then the program
#   web     the Froglet-written frog: build --target web, then node with Tools/FletSelfHost/tests/shortcuts_web.mjs
#   jvm     the Froglet-written frog's bytecode, then FletJvm (hosted on the C# VM) to class files, then java
#   check   the Froglet-written frog: check --no-fix (its diagnostics, to compare with the C# frog's refusals)
# Every engine sees only /tmp/qa (a copy of the checkout in /tmp/qa/repo, the dotnet runtime in /tmp/qa/rt): the
# sandbox hides /home. QA (default /tmp/qa) and ENGINES (default all) can be set.
set -u
QA=${QA:-/tmp/qa}
here=$(cd "$(dirname "$0")" && pwd)
box=$here/qa_sandbox.sh
program=${1:?usage: run_engines.sh <program.flet> <job folder>}
job=${2:?usage: run_engines.sh <program.flet> <job folder>}
ENGINES=${ENGINES:-"csvm fletvm llvm web jvm check"}
repo=$QA/repo
csfrog=$repo/Tools/FrogCli/bin/Debug/net10.0/frog
frog=$QA/sc/frog-next
fletvm=$QA/bin/fletvm
node=/usr/local/bin/node
dot="DOTNET_ROOT=$QA/rt/dotnet DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_gcServer=0 DOTNET_EnableWriteXorExecute=0"
# W^X is off: under the sandbox the C# frog aborts at start-up with it on (its double mapping fails there).
selfenv="FROG_REPO_ROOT=$repo FROG_JOBS=1"

mkdir -p "$job"
job=$(cd "$job" && pwd)
cp "$program" "$job/main.flet"

# step <sub folder> <seconds> <memory MiB or 0> <nproc> [NAME=value...] -- <program> [arguments...]
# Runs one sandboxed step in <job>/<sub>, a copy of what the step needs being there already.
step() {
    local sub=$1 s=$2 m=$3 n=$4; shift 4
    mkdir -p "$job/$sub"
    QA_NPROC=$n "$box" "$job/$sub" "$s" "$m" hide-home "$@"
}

normalize() { # normalize <folder>: stdout, [exit], [error]
    local d=$1 rc
    rc=$(cat "$d/status" 2>/dev/null || echo 70)
    sed 's/[[:space:]]*$//' "$d/stdout" 2>/dev/null | awk '{l[n++]=$0} END{e=n; while(e>0 && l[e-1]=="") e--; for(i=0;i<e;i++) print l[i]}'
    echo "[exit $rc]"
    local code
    code=$(grep -v '^warning' "$d/stderr" 2>/dev/null | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1)
    [ -n "$code" ] && echo "[error $code]"
    return 0
}

code_of() { grep -v '^warning' "$1" 2>/dev/null | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1; }

cell() { printf '%s\n' "$2" > "$job/$1.cell"; }

judge() { # judge <engine> <run folder>
    normalize "$2" > "$job/$1.txt"
    local rc; rc=$(cat "$2/status" 2>/dev/null || echo 70)
    if [ "$rc" -eq 137 ]; then cell "$1" "crashes timeout"
    elif [ "$rc" -ge 128 ]; then cell "$1" "crashes signal $((rc - 128)): $(grep -v '^warning' "$2/stderr" | head -n 1 | cut -c1-120)"
    else cell "$1" ran; fi
}

for e in $ENGINES; do
    case $e in
    csvm)
        mkdir -p "$job/csvm.d"; cp "$job/main.flet" "$job/csvm.d/"
        step csvm.d 40 0 512 $dot -- "$csfrog" run --vm main.flet
        if grep -q 'Compilation failed\|^error FLET1\|^error FLET0' "$job/csvm.d/stderr" && [ ! -s "$job/csvm.d/stdout" ]; then
            normalize "$job/csvm.d" > "$job/csvm.txt"; cell csvm "refused $(code_of "$job/csvm.d/stderr")"
        else judge csvm "$job/csvm.d"; fi
        ;;
    check)
        mkdir -p "$job/check.d"; cp "$job/main.flet" "$job/check.d/"
        step check.d 60 4096 1 $selfenv -- "$frog" check --no-fix main.flet
        { grep -E '^(error|warning)' "$job/check.d/stdout" "$job/check.d/stderr" -h | head -n 5; echo "[exit $(cat "$job/check.d/status")]"; } > "$job/check.txt"
        cell check "exit $(cat "$job/check.d/status")"
        ;;
    fletvm|jvm)
        if [ ! -f "$job/bc.d/main.fletbc" ] && [ ! -f "$job/bc.d/.tried" ]; then
            mkdir -p "$job/bc.d"; cp "$job/main.flet" "$job/bc.d/"
            step bc.d 60 4096 1 $selfenv -- "$frog" build --bytecode main.flet -o main.fletbc
            touch "$job/bc.d/.tried"
        fi
        if [ ! -f "$job/bc.d/main.fletbc" ]; then
            normalize "$job/bc.d" > "$job/$e.txt"; cell "$e" "refused $(code_of "$job/bc.d/stderr")"; continue
        fi
        if [ "$e" = fletvm ]; then
            mkdir -p "$job/fletvm.d"; cp "$job/bc.d/main.fletbc" "$job/fletvm.d/"
            step fletvm.d 30 2048 1 "FLETVM_FILE=$job/fletvm.d/main.fletbc" -- "$fletvm"
            vcode=$(grep -o -m1 '^error FLETVM[0-9]*' "$job/fletvm.d/stderr" | sed 's/^error //')
            if [ -n "$vcode" ] && [ "$(cat "$job/fletvm.d/status")" = 1 ] && [ ! -s "$job/fletvm.d/stdout" ]; then
                normalize "$job/fletvm.d" > "$job/fletvm.txt"; cell fletvm "refused $vcode"
            else judge fletvm "$job/fletvm.d"; fi
        else
            mkdir -p "$job/jvmc.d/out"; cp "$job/bc.d/main.fletbc" "$job/jvmc.d/"
            step jvmc.d 90 0 512 $dot "FLETJVM_FILE=$job/jvmc.d/main.fletbc" "FLETJVM_OUT=$job/jvmc.d/out" -- \
                "$csfrog" run --vm "$repo/Tools/FletJvm/main.flet"
            if [ ! -f "$job/jvmc.d/out/FrogletModule\$Impl.class" ]; then
                normalize "$job/jvmc.d" > "$job/jvm.txt"; cell jvm "refused $(code_of "$job/jvmc.d/stdout")$(code_of "$job/jvmc.d/stderr")"
            else
                mkdir -p "$job/jvm.d"
                step jvm.d 30 0 512 -- /usr/bin/java -Xmx512m -cp "$QA/jrt:$job/jvmc.d/out" FletJvmMain 'FrogletModule$Impl'
                judge jvm "$job/jvm.d"
            fi
        fi
        ;;
    llvm)
        # The runtime objects, built once outside (a trusted hello program), copied into the job: the cache must be writable.
        mkdir -p "$job/llvmc.d/home/.frog/cache/selfhost-rt"; cp "$job/main.flet" "$job/llvmc.d/"
        cp "$QA"/frogcache/.frog/cache/selfhost-rt/*rt-rel.o* "$job/llvmc.d/home/.frog/cache/selfhost-rt/"
        step llvmc.d 180 0 256 $selfenv "USERPROFILE=$job/llvmc.d/home" -- "$frog" build --native --cc "$QA/bin/cc-gnu" -o main.native main.flet
        if [ ! -x "$job/llvmc.d/main.native" ]; then
            normalize "$job/llvmc.d" > "$job/llvm.txt"
            if [ "$(cat "$job/llvmc.d/status")" -ge 124 ]; then cell llvm "crashes compiler status $(cat "$job/llvmc.d/status")"
            else cell llvm "refused $(code_of "$job/llvmc.d/stderr")$(code_of "$job/llvmc.d/stdout")"; fi
        else
            mkdir -p "$job/llvm.d"; cp "$job/llvmc.d/main.native" "$job/llvm.d/"
            step llvm.d 30 2048 64 -- "$job/llvm.d/main.native"
            judge llvm "$job/llvm.d"
        fi
        ;;
    web)
        mkdir -p "$job/webc.d"; cp "$job/main.flet" "$job/webc.d/"
        step webc.d 120 4096 1 $selfenv -- "$frog" build --target web main.flet -o out
        js=$(ls "$job/webc.d/out"/*.js 2>/dev/null | grep -v '/froglet-vm.js$' | head -n 1)
        if [ -z "$js" ]; then
            normalize "$job/webc.d" > "$job/web.txt"; cell web "refused $(code_of "$job/webc.d/stderr")$(code_of "$job/webc.d/stdout")"
        else
            mkdir -p "$job/web.d"; cp -R "$job/webc.d/out" "$job/web.d/"
            step web.d 30 0 64 -- "$node" "$repo/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$job/web.d/out/$(basename "$js")"
            judge web "$job/web.d"
        fi
        ;;
    esac
done
exit 0
