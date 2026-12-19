#!/usr/bin/env bash
# The web findings of the qwen compiler audit (Tools/FrogletEvals/reports/qwen-compiler-audit.md on the branch
# audit/qwen-compilers) that this tree carries: Q1, Q2 and Q3, fixed on fix/web-defaults-errors. Each case of cases/ is
# a minimal program; cases/<case>.expected is what the C# virtual machine (`frog run --vm`, the reference) prints, then
# "[exit <status>]", then "[error <first FLET code>]" when it failed, as tests/backends does. findings.tsv lists, per
# case, the engine that disagreed, the state and a note:
#   fixed   must pass: `ok`, or `FAIL` when the engine differs from the reference again (a regression);
#   open    an expected failure: `still failing` while the bug is there, `NOW PASSES` once fixed (then mark it fixed).
#
#   Tools/FletSelfHost/tests/qwen_audit/cases.sh <C# frog> <native frog> <work folder>
#   Tools/FletSelfHost/tests/qwen_audit/cases.sh <C# frog> expected       (writes cases/*.expected again)
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog, used only to write the expected files. <native frog>: a frog built
# from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). The cases are short programs written for this suite, so
# they run without a sandbox. Engine: web (`build --target web`, then node with tests/shortcuts_web.mjs).
# The audit branch's own copy of this script also runs llvm, fletvm, jvm and check findings; only the web engine is
# needed here.
# Output: one line per finding, then a count. Exit 0 when every fixed finding passes and no open one changed state.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../../.." && pwd)
csfrog=$(cd "$(dirname "${1:?usage: cases.sh <C# frog> <native frog> <work folder>}")" && pwd)/$(basename "$1")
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

frog=${2:?usage: cases.sh <C# frog> <native frog> <work folder>}
work=${3:?usage: cases.sh <C# frog> <native frog> <work folder>}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home

# run <case> <engine>: writes $work/<case>.<engine>.txt, the normalized result.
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
    *) echo "unknown engine $e" > "$d.txt" ;;
    esac
}

passing=0; failing=0; open=0; changed=0
while IFS=$'\t' read -r c e state note; do
    case $c in ''|'#'*|case) continue ;; esac
    run "$c" "$e"
    got=$work/$c.$e.txt
    want=$(cat "$cases/$c.expected")
    first=$(diff <(echo "$want") "$got" | grep -m2 '^[<>]' | tr '\n' ' ' | cut -c1-140)
    if [ "$state" = fixed ]; then
        if [ "$want" = "$(cat "$got")" ]; then passing=$((passing + 1)); echo "ok            $c ($e)"
        else failing=$((failing + 1)); echo "FAIL          $c ($e, fixed, differs again): $first"; fi
    elif [ "$want" = "$(cat "$got")" ]; then
        changed=$((changed + 1)); echo "NOW PASSES    $c ($e, was $state): mark it fixed in findings.tsv"
    else
        open=$((open + 1)); echo "still failing $c ($e, $state): $first"
    fi
done < "$here/findings.tsv"
echo "$passing fixed findings pass, $failing fail; $open open findings still failing, $changed now passing"
[ "$failing" -eq 0 ] && [ "$changed" -eq 0 ]
