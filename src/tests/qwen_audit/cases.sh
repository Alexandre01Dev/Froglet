#!/usr/bin/env bash
# The findings of the qwen compiler audit (Tools/FrogletEvals/reports/qwen-compiler-audit.md) as expected failures.
# Each case of cases/ is a minimal program; cases/<case>.expected is what the C# virtual machine (`frog run --vm`, the
# reference) prints, then "[exit <status>]", then "[error <first FLET code>]" when it failed, as tests/backends does.
# findings.tsv lists, per case, the engine that disagreed, the state (open: a bug to fix; known: a documented gap;
# fixed: closed, Q1 to Q3 on fix/web-defaults-errors) and a note. This script runs every case on the engines its
# findings name and says, for each finding, whether it still behaves as recorded: a fixed finding must pass (`ok`, or
# `FAIL` when the engine differs from the reference again, a regression); an open or known one is an expected failure.
#
#   Tools/FletSelfHost/tests/qwen_audit/cases.sh <C# frog> <native frog> <work folder> [<FletVm binary>]
#   Tools/FletSelfHost/tests/qwen_audit/cases.sh <C# frog> expected       (writes cases/*.expected again)
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog. <native frog>: a frog built from Tools/FrogCliSelfHost
# (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm built by the C# frog's C backend (tests/backends/README.md);
# without it the fletvm findings are skipped. The cases are short programs written for this suite, so they run without
# a sandbox. Engines: web (`build --target web`, then node with tests/shortcuts_web.mjs), llvm (`build --native`),
# fletvm (`build --bytecode`, then FletVm), check (`check --no-fix`: its first error code against the expected one),
# check-location (the first diagnostic's code and line:column, the C# frog's `check` against the Froglet-written one),
# jvm (`build --bytecode`, then FletJvm on the C# VM, then java).
# Output: `ok` or `FAIL` per fixed finding, `still failing` per open or known finding that still differs, `NOW PASSES`
# per open or known finding that matches the reference (fixed: mark it so in findings.tsv and in the report), then a
# count. Exit 0 when every fixed finding passes and no other finding changed state.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../../.." && pwd)
csfrog=$(cd "$(dirname "${1:?usage: cases.sh <C# frog> <native frog> <work folder> [<FletVm binary>]}")" && pwd)/$(basename "$1")
cases=$here/cases

normalize() { # normalize <stdout> <stderr> <status>
    sed 's/[[:space:]]*$//' "$1" | awk '{l[n++]=$0} END{e=n; while(e>0 && l[e-1]=="") e--; for(i=0;i<e;i++) print l[i]}'
    echo "[exit $3]"
    local code
    code=$(grep -v '^warning' "$2" 2>/dev/null | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1)
    [ -n "$code" ] && echo "[error $code]"
    return 0
}

if [ "${2:-}" = expected ]; then
    w=$(mktemp -d)
    for f in "$cases"/*.flet; do
        c=$(basename "$f" .flet)
        (cd "$cases" && timeout 60 "$csfrog" run --vm "$c.flet" > "$w/out" 2> "$w/err" < /dev/null)
        normalize "$w/out" "$w/err" $? > "$cases/$c.expected"
    done
    rm -r "$w"
    echo "expected: $(ls "$cases"/*.flet | wc -l) cases"
    exit 0
fi

frog=${2:?usage: cases.sh <C# frog> <native frog> <work folder> [<FletVm binary>]}
work=${3:?usage: cases.sh <C# frog> <native frog> <work folder> [<FletVm binary>]}
fletvm=${4:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
cc=$work/cc-gnu
[ -x "$cc" ] || { printf '#!/bin/sh\nexec clang -D_GNU_SOURCE "$@"\n' > "$cc"; chmod +x "$cc"; }

# run <case> <engine>: writes $work/<case>.<engine>.txt, the normalized result, or "skip".
run() {
    local c=$1 e=$2 d=$work/$1.$2
    rm -rf "$d"; mkdir -p "$d"; cp "$cases/$c.flet" "$d/main.flet"
    case $e in
    web)
        (cd "$d" && timeout 300 "$frog" build --target web main.flet -o out > build.log 2>&1)
        local js; js=$(ls "$d"/out/*.js 2>/dev/null | grep -v '/froglet-vm.js$' | head -n 1)
        if [ -z "$js" ]; then normalize /dev/null "$d/build.log" 1 > "$d.txt"; return; fi
        (cd "$d" && timeout 30 node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$js" > out.txt 2> err.txt < /dev/null)
        normalize "$d/out.txt" "$d/err.txt" $? > "$d.txt" ;;
    llvm)
        (cd "$d" && timeout 300 "$frog" build --native --cc "$cc" -o main.native main.flet > build.log 2>&1)
        if [ ! -x "$d/main.native" ]; then normalize /dev/null "$d/build.log" 1 > "$d.txt"; return; fi
        (cd "$d" && timeout 30 ./main.native > out.txt 2> err.txt < /dev/null)
        normalize "$d/out.txt" "$d/err.txt" $? > "$d.txt" ;;
    fletvm|jvm)
        (cd "$d" && timeout 300 "$frog" build --bytecode main.flet -o main.fletbc > build.log 2>&1)
        if [ ! -f "$d/main.fletbc" ]; then normalize /dev/null "$d/build.log" 1 > "$d.txt"; return; fi
        if [ "$e" = fletvm ]; then
            [ -n "$fletvm" ] || { echo skip > "$d.txt"; return; }
            (cd "$d" && FLETVM_FILE=$d/main.fletbc timeout 30 "$fletvm" > out.txt 2> err.txt < /dev/null)
            normalize "$d/out.txt" "$d/err.txt" $? > "$d.txt"
        else
            local jrt=$work/jrt
            if [ ! -f "$jrt/FletJvmMain.class" ]; then
                mkdir -p "$jrt"
                javac -d "$jrt" "$root/Tools/FletJvm/runtime/dev/froglet/FrogletException.java" \
                    "$root/Tools/FletJvm/runtime/FletJvmMain.java" \
                    "$root/Tools/FrogJava/runtime/src/main/java/dev/froglet/jvm/JvmHost.java" > "$work/javac.log" 2>&1
            fi
            (cd "$root/Tools/FletJvm" && FLETJVM_FILE=$d/main.fletbc FLETJVM_OUT=$d/classes timeout 90 "$csfrog" run --vm main.flet \
                > "$d/jvm.log" 2>&1 < /dev/null)
            if [ ! -f "$d/classes/FrogletModule\$Impl.class" ]; then normalize /dev/null "$d/jvm.log" 1 > "$d.txt"; return; fi
            (cd "$d" && timeout 30 java -cp "$jrt:$d/classes" FletJvmMain 'FrogletModule$Impl' > out.txt 2> err.txt < /dev/null)
            normalize "$d/out.txt" "$d/err.txt" $? > "$d.txt"
        fi ;;
    check-location)
        # The first diagnostic of each frog's `check`: code, then line:column. The C# frog's is the reference.
        (cd "$d" && timeout 120 "$csfrog" check main.flet > cs.txt 2>&1 < /dev/null)
        (cd "$d" && timeout 120 "$frog" check --no-fix main.flet > out.txt 2>&1 < /dev/null)
        first_location "$d/cs.txt" > "$d.want"
        first_location "$d/out.txt" > "$d.txt" ;;
    check)
        (cd "$d" && timeout 120 "$frog" check --no-fix main.flet > out.txt 2>&1 < /dev/null)
        local st=$?
        # Compared on the first error code alone: the C# frog's refusal ([error X] of the expected file) or none.
        { echo "[check exit $st]"; grep -v '^warning' "$d/out.txt" | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1; } > "$d.txt" ;;
    esac
}

first_location() { # first_location <compiler output>: "<code> <line:column>" of its first error
    echo "$(grep -o -m1 '^error FLET[A-Z]*[0-9]*' "$1" | sed 's/^error //') $(grep -o -m1 'main\.flet:[0-9]*:[0-9]*' "$1" | sed 's/^main\.flet://')"
}

# The reference for `check`: the C# frog refuses (exit 1 and a FLET1xxx code) or accepts.
check_expected() {
    local c=$1
    if grep -q '^\[error FLET1' "$cases/$c.expected" && [ "$(grep -c '' "$cases/$c.expected")" -le 3 ]; then
        echo "[check exit 1]"; grep -o 'FLET1[0-9]*' "$cases/$c.expected" | head -n 1
    else echo "[check exit 0]"; fi
}

passing=0; failing=0; open=0; changed=0; skipped=0
while IFS=$'\t' read -r c e state note; do
    case $c in ''|'#'*|case) continue ;; esac
    run "$c" "$e"
    got=$work/$c.$e.txt
    if [ "$(cat "$got")" = skip ]; then skipped=$((skipped + 1)); echo "skip          $c ($e): no FletVm binary"; continue; fi
    if [ "$e" = check ]; then want=$(check_expected "$c")
    elif [ "$e" = check-location ]; then want=$(cat "$work/$c.$e.want")
    else want=$(cat "$cases/$c.expected"); fi
    first=$(diff <(echo "$want") "$got" | grep -m2 '^[<>]' | tr '\n' ' ' | cut -c1-140)
    if [ "$state" = fixed ]; then
        if [ "$want" = "$(cat "$got")" ]; then passing=$((passing + 1)); echo "ok            $c ($e)"
        else failing=$((failing + 1)); echo "FAIL          $c ($e, fixed, differs again): $first"; fi
    elif [ "$want" = "$(cat "$got")" ]; then
        changed=$((changed + 1)); echo "NOW PASSES    $c ($e, was $state): mark it fixed in findings.tsv and in the report"
    else
        open=$((open + 1)); echo "still failing $c ($e, $state): $first"
    fi
done < "$here/findings.tsv"
echo "$passing fixed findings pass, $failing fail; $open findings still failing, $changed now passing, $skipped skipped"
[ "$failing" -eq 0 ] && [ "$changed" -eq 0 ]
