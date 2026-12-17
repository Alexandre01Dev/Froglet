#!/usr/bin/env bash
# The backend table of step P3.3: runs every probe of probes/ on every backend that can run a program on this machine,
# compares what it prints with the C# virtual machine (probes/<name>.expected, written by `frog run --vm`), and writes
# TABLE.md beside this script: one row per probe, one column per backend.
#
#   Tools/FletSelfHost/tests/backends/table.sh <C# frog> <work folder> [stage]
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (dotnet build Tools/FrogCli -c Debug). <work folder>: any folder; it
# keeps the assembled CLI, the binaries and the results (about 100 MB at most; remove it afterwards).
# Without a stage every stage runs in turn (about 30 minutes). Each stage stays under 10 minutes:
#   expected        writes probes/<name>.expected from `frog run --vm` (only when a probe was added or changed)
#   cs <k|all>      chunk k (0, 1, 2, ...) on the C# IL tier (`frog run --il`) and the C# C backend (`frog build --native`)
#   build <k>       chunk k compiled by the Froglet-written compiler, hosted on the C# IL tier as one process:
#                   a native program (FletLlvm, `build --native`) and a bytecode file (`build --bytecode`) per probe
#   run <k>         chunk k run: the native programs, FletVm on the bytecode, FletJvm on the bytecode then java
#   table           writes TABLE.md from the results; its last line: "N probes, B backends, G gaps"
#   chunks          prints the number of chunks
# CHUNK (default 60) is the number of probes per chunk. PROBES="a b c" limits every stage to those probes (for a fix).
#
# The backends (columns): il (C# IL tier), c (C# C backend, clang), llvm (Froglet-written compiler + FletLlvm, clang),
# fletvm (Froglet-written compiler + FletVm, built natively from Tools/FletVm by the C# C backend), jvm (Froglet-written
# compiler + FletJvm hosted on the C# VM, then java). What a run prints is compared as: its standard output, then
# "[exit <status>]", then "[error <code>]" with the first FLET code of its error output (warnings aside).
# A cell is: same; differs; refused at compile time (<code>); crashes (a signal or 20 s without ending); not built.
set -u
csfrog=$(cd "$(dirname "${1:?usage: table.sh <C# frog> <work folder> [stage]}")" && pwd)/$(basename "$1")
work=${2:?usage: table.sh <C# frog> <work folder> [stage]}
stage=${3:-all}
arg=${4:-}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../../.." && pwd)
probes=$here/probes
chunk=${CHUNK:-60}
mkdir -p "$work"
work=$(cd "$work" && pwd)
backends="il c llvm fletvm jvm"

all_probes() {
    if [ -n "${PROBES:-}" ]; then for p in $PROBES; do echo "$p"; done
    else ls "$probes" | sed -n 's/\.flet$//p'; fi
}
chunk_probes() { all_probes | tail -n +$(( $1 * chunk + 1 )) | head -n "$chunk"; }
chunk_count() { echo $(( ( $(all_probes | wc -l) + chunk - 1 ) / chunk )); }

# The C compiler for both C backends: glibc hides strdup, realpath and PATH_MAX under -std=c11 without _GNU_SOURCE.
cc=$work/cc-gnu
if [ ! -x "$cc" ]; then printf '#!/bin/sh\nexec clang -D_GNU_SOURCE "$@"\n' > "$cc"; chmod +x "$cc"; fi

# normalize <stdout file> <stderr file> <status>: what a run is compared on.
normalize() {
    sed 's/[[:space:]]*$//' "$1" | awk '{l[n++]=$0} END{e=n; while(e>0 && l[e-1]=="") e--; for(i=0;i<e;i++) print l[i]}'
    echo "[exit $3]"
    local code
    code=$(grep -v '^warning' "$2" 2>/dev/null | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1)
    [ -n "$code" ] && echo "[error $code]"
    return 0
}

# record <backend> <probe> <status> [detail]: one cell. The run's normalized output is in res/<backend>/<probe>.txt.
record() {
    mkdir -p "$work/res/$1"
    printf '%s\t%s\n' "$3" "${4:-}" > "$work/res/$1/$2.cell"
}

# judge <backend> <probe> <stdout> <stderr> <status>
judge() {
    local b=$1 p=$2 out=$3 err=$4 rc=$5
    mkdir -p "$work/res/$b"
    normalize "$out" "$err" "$rc" > "$work/res/$b/$p.txt"
    if [ "$rc" -eq 124 ] || [ "$rc" -ge 128 ]; then
        record "$b" "$p" crashes "status $rc: $(grep -v '^warning' "$err" | head -n 1 | cut -c1-120)"
    elif cmp -s "$probes/$p.expected" "$work/res/$b/$p.txt"; then
        record "$b" "$p" same
    else
        local first
        first=$(diff "$probes/$p.expected" "$work/res/$b/$p.txt" | grep -m2 '^[<>]' | tr '\n' ' ' | cut -c1-160)
        record "$b" "$p" differs "$first"
    fi
}

# The first diagnostic code of a refused compilation, or a short reason.
refusal() {
    local code
    code=$(grep -v '^warning' "$1" | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1)
    if [ -n "$code" ]; then echo "$code"
    elif grep -q 'C compiler rejected\|clang: error\|error:' "$1"; then echo "C compiler"
    else echo "no output"; fi
}

stage_expected() {
    for p in $(all_probes); do
        local d=$work/expected; mkdir -p "$d"
        (cd "$probes" && timeout 30 "$csfrog" run --vm "$p.flet" > "$d/$p.out" 2> "$d/$p.err" < /dev/null)
        normalize "$d/$p.out" "$d/$p.err" $? > "$probes/$p.expected"
    done
    echo "expected: $(all_probes | wc -l) probes"
}

stage_cs() {
    local d=$work/cs; mkdir -p "$d" "$work/bin/c"
    for p in $(chunk_probes "$1"); do
        (cd "$probes" && timeout 30 "$csfrog" run --il "$p.flet" > "$d/$p.il.out" 2> "$d/$p.il.err" < /dev/null)
        local rc=$?
        if grep -q 'Compilation failed\|cannot compile this program' "$d/$p.il.err"; then record il "$p" refused "$(refusal "$d/$p.il.err")"
        else judge il "$p" "$d/$p.il.out" "$d/$p.il.err" $rc; fi
        rm -f "$work/bin/c/$p"
        (cd "$probes" && FROGLET_CC=$cc timeout 120 "$csfrog" build --native "$p.flet" -o "$work/bin/c/$p" \
            > "$d/$p.c.build" 2>&1 < /dev/null)
        local brc=$?
        if [ ! -x "$work/bin/c/$p" ]; then
            if [ $brc -ge 124 ]; then record c "$p" crashes "the compiler stopped with status $brc"
            else record c "$p" refused "$(refusal "$d/$p.c.build")"; fi
            continue
        fi
        (cd "$probes" && timeout 20 "$work/bin/c/$p" > "$d/$p.c.out" 2> "$d/$p.c.err" < /dev/null)
        judge c "$p" "$d/$p.c.out" "$d/$p.c.err" $?
        rm -f "$work/bin/c/$p"
    done
    echo "cs $1: done"
}

assemble_cli() {
    local src=$work/src
    [ -f "$src/.assembled" ] && return 0
    rm -rf "$src"; mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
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
    sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR\n    capability fs "\/"/' "$src/project.pad"
    touch "$src/.assembled"
}

stage_build() {
    assemble_cli
    local boot=$work/src/backends_boot_$1.flet calls="" n=0
    mkdir -p "$work/bin/llvm" "$work/bin/fbc" "$work/build" "$work/home"
    # The runtime's objects are cached by name, not by content: compile them again from this tree.
    rm -f "$work"/home/.frog/cache/selfhost-rt/*.o
    {
        echo 'import Cli.Commands.{runCli};'
        for p in $(chunk_probes "$1"); do
            n=$((n + 1)); calls="$calls b$n();"
            rm -f "$work/bin/llvm/$p" "$work/bin/fbc/$p.fletbc"
            echo "fun b$n() {"
            for kind in native bytecode; do
                local out=$work/bin/llvm/$p
                [ $kind = bytecode ] && out=$work/bin/fbc/$p.fletbc
                echo "    print(\"=== $p $kind\");"
                echo "    try { print(\"rc\", runCli([\"build\", \"--$kind\", \"--cc\", \"$cc\", \"--runtime\", \"$root\", \"-o\", \"$out\", \"$probes/$p.flet\"])); } catch (e: Error) { print(\"error: compiler stopped:\", e.code, e.message); }"
            done
            echo "}"
        done
        echo "$calls"
    } > "$boot"
    (cd "$work/src" && USERPROFILE=$work/home timeout 590 "$csfrog" run --il "$(basename "$boot")" \
        > "$work/build/chunk-$1.log" 2>&1 < /dev/null)
    echo "build $1: hosted run exited $?"
    for p in $(chunk_probes "$1"); do
        for kind in native bytecode; do
            awk -v s="=== $p $kind" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/build/chunk-$1.log" \
                > "$work/build/$p.$kind.log"
        done
    done
}

stage_run() {
    local d=$work/run; mkdir -p "$d" "$work/jvm"
    if [ ! -x "$work/bin/fletvm" ]; then
        (cd "$root/Tools/FletVm" && FROGLET_CC=$cc timeout 590 "$csfrog" build --native main.flet -o "$work/bin/fletvm" \
            > "$work/fletvm-build.log" 2>&1 < /dev/null)
    fi
    if [ ! -f "$work/jrt/FletJvmMain.class" ]; then
        mkdir -p "$work/jrt"
        javac -d "$work/jrt" "$root/Tools/FletJvm/runtime/dev/froglet/FrogletException.java" \
            "$root/Tools/FletJvm/runtime/FletJvmMain.java" \
            "$root/Tools/FrogJava/runtime/src/main/java/dev/froglet/jvm/JvmHost.java" > "$work/javac.log" 2>&1
    fi
    for p in $(chunk_probes "$1"); do
        if [ ! -f "$work/build/$p.native.log" ]; then
            for b in llvm fletvm jvm; do record $b "$p" "not built" "no build stage for this probe"; done
            continue
        fi
        if [ -x "$work/bin/llvm/$p" ]; then
            (cd "$probes" && timeout 20 "$work/bin/llvm/$p" > "$d/$p.llvm.out" 2> "$d/$p.llvm.err" < /dev/null)
            judge llvm "$p" "$d/$p.llvm.out" "$d/$p.llvm.err" $?
            rm -f "$work/bin/llvm/$p"
        else
            record llvm "$p" refused "$(refusal "$work/build/$p.native.log")"
        fi
        local bc=$work/bin/fbc/$p.fletbc
        if [ ! -f "$bc" ]; then
            record fletvm "$p" refused "$(refusal "$work/build/$p.bytecode.log")"
            record jvm "$p" refused "$(refusal "$work/build/$p.bytecode.log")"
            continue
        fi
        if [ -x "$work/bin/fletvm" ]; then
            (cd "$probes" && FLETVM_FILE=$bc timeout 20 "$work/bin/fletvm" > "$d/$p.fletvm.out" 2> "$d/$p.fletvm.err" < /dev/null)
            local vrc=$?
            # FletVm refuses a module it cannot run with "error FLETVM...: ..." and status 1, before the program runs.
            local vcode
            vcode=$(grep -o -m1 '^error FLETVM[0-9]*' "$d/$p.fletvm.err" | sed 's/^error //')
            if [ -n "$vcode" ] && [ $vrc -eq 1 ] && [ ! -s "$d/$p.fletvm.out" ]; then record fletvm "$p" refused "$vcode"
            else judge fletvm "$p" "$d/$p.fletvm.out" "$d/$p.fletvm.err" $vrc; fi
        else
            record fletvm "$p" "not built" "FletVm did not build: $(grep -m1 error "$work/fletvm-build.log")"
        fi
        rm -rf "$work/jvm/$p"
        (cd "$root/Tools/FletJvm" && FLETJVM_FILE=$bc FLETJVM_OUT=$work/jvm/$p timeout 60 "$csfrog" run --vm main.flet \
            > "$d/$p.fletjvm.log" 2>&1 < /dev/null)
        if [ ! -f "$work/jvm/$p/FrogletModule\$Impl.class" ]; then
            record jvm "$p" refused "$(refusal "$d/$p.fletjvm.log")"
        else
            (cd "$probes" && timeout 20 java -cp "$work/jrt:$work/jvm/$p" FletJvmMain 'FrogletModule$Impl' \
                > "$d/$p.jvm.out" 2> "$d/$p.jvm.err" < /dev/null)
            judge jvm "$p" "$d/$p.jvm.out" "$d/$p.jvm.err" $?
        fi
        rm -rf "$work/jvm/$p"
    done
    echo "run $1: done"
}

stage_table() {
    local t=$here/TABLE.md n=0 gaps=0
    local known=$here/known.tsv
    {
        echo "# What each backend does with the probes"
        echo
        echo "Written by \`table.sh\` (README.md). Reference: the C# virtual machine (\`frog run --vm\`), whose output is"
        echo "\`probes/<name>.expected\`. Columns: \`il\` the C# IL tier, \`c\` the C# C backend, \`llvm\` the Froglet-written"
        echo "compiler with FletLlvm, \`fletvm\` the Froglet-written compiler with FletVm, \`jvm\` the Froglet-written compiler"
        echo "with FletJvm and java."
        echo
        echo "| probe | il | c | llvm | fletvm | jvm |"
        echo "|---|---|---|---|---|---|"
        for p in $(all_probes); do
            local row="| $p |"
            for b in $backends; do
                local f=$work/res/$b/$p.cell st="not built" why=""
                [ -f "$f" ] && IFS=$'\t' read -r st why < "$f"
                case $st in refused) row="$row refused at compile time ($why) |" ;; *) row="$row $st |" ;; esac
            done
            echo "$row"
        done
        echo
        echo "## Summary per backend"
        echo
        echo "| backend | same | differs | refused at compile time | crashes | not built |"
        echo "|---|---|---|---|---|---|"
        for b in $backends; do
            local s=0 d=0 r=0 c=0 x=0
            for p in $(all_probes); do
                local f=$work/res/$b/$p.cell st="not built"
                [ -f "$f" ] && st=$(cut -f1 "$f")
                case $st in same) s=$((s+1));; differs) d=$((d+1));; refused) r=$((r+1));; crashes) c=$((c+1));; *) x=$((x+1));; esac
            done
            echo "| $b | $s | $d | $r | $c | $x |"
        done
        echo
        echo "## Gaps (every cell that is not \`same\`), with the first differing line (< expected, > got)"
        echo
        for b in $backends; do
            echo "### $b"
            echo
            for p in $(all_probes); do
                local f=$work/res/$b/$p.cell st="not built" why=""
                [ -f "$f" ] && IFS=$'\t' read -r st why < "$f"
                [ "$st" = same ] && continue
                local note=""
                [ -f "$known" ] && note=$(awk -F'\t' -v p="$p" -v b="$b" '$1 == p && ($2 == b || $2 == "*") {print $3; exit}' "$known")
                echo "- \`$p\`: $st${why:+: \`$(echo "$why" | tr '`|' "' ")\`}${note:+ — $note}"
            done
            echo
        done
    } > "$t.tmp"
    n=$(all_probes | wc -l)
    gaps=$(grep -c '^- `' "$t.tmp")
    echo "$n probes, $(echo $backends | wc -w) backends, $gaps gaps" >> "$t.tmp"
    mv "$t.tmp" "$t"
    tail -n 1 "$t"
}

case $stage in
    expected) stage_expected ;;
    cs) if [ "$arg" = all ]; then for k in $(seq 0 $(( $(chunk_count) - 1 ))); do stage_cs "$k"; done; else stage_cs "$arg"; fi ;;
    build) stage_build "$arg" ;;
    run) stage_run "$arg" ;;
    table) stage_table ;;
    chunks) chunk_count ;;
    all)
        for k in $(seq 0 $(( $(chunk_count) - 1 ))); do stage_cs "$k"; stage_build "$k"; stage_run "$k"; done
        stage_table ;;
    *) echo "table.sh: unknown stage $stage" >&2; exit 2 ;;
esac
