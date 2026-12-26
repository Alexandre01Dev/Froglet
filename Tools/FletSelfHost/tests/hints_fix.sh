#!/usr/bin/env bash
# Proves the certain repairs of the hint tests (Tools/FletSelfHost/tests/hints): every folder holding an
# expected-output.txt has a failing.flet whose hint is certain. The script copies each failing.flet, runs the
# Froglet-written `frog fix` on it, checks that fix says the file compiles, then runs the repaired file and compares
# what it prints with expected-output.txt. A folder holding fix-tocheck.txt instead is a guard: frog fix must leave
# the repair to check, print no "fixed" line and print each line of fix-tocheck.txt.
# A screen (failing.fletx, read as candidate.fletx, with the folder's .moss files beside it) cannot be run by the C# frog:
# its certain repair is proved by `frog fix` saying it compiles and by the repaired file being expected-fixed.fletx.
#
#   Tools/FletSelfHost/tests/hints_fix.sh [<work folder>] [--frog <C# frog>]
#   Tools/FletSelfHost/tests/hints_fix.sh --native <absolute path to frog> [<work folder>]
#
# By default the C# frog (dotnet build Tools/FrogCli -c Debug) hosts all fixes in one `run --il` and runs the repairs.
# --native uses the supplied frog for fix and web builds, and Node to run the repaired programs. No C# build is needed.
# Exit 0 when every case passes.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=""; frog=""; native=""
while [ $# -gt 0 ]; do
    case $1 in
        --frog) frog=$2; shift 2;;
        --native)
            case ${2:-} in
                /*) native=$2; shift 2;;
                *) echo "--native requires an absolute path to frog" >&2; exit 2;;
            esac;;
        *) work=$1; shift;;
    esac
done
if [ -n "$native" ]; then
    [ -z "$frog" ] || { echo "choose either --native or --frog" >&2; exit 2; }
    [ -f "$native" ] && [ -x "$native" ] || { echo "no executable native frog at $native" >&2; exit 2; }
    command -v node >/dev/null || { echo "--native needs Node to run the web bundles" >&2; exit 2; }
else
    frog=${frog:-$root/Tools/FrogCli/bin/Debug/net10.0/frog}
    [ -x "$frog" ] || { echo "no C# frog at $frog: dotnet build Tools/FrogCli -c Debug" >&2; exit 2; }
fi
[ -n "$work" ] || work=$(mktemp -d "${TMPDIR:-/tmp}/hints_fix.XXXXXX") || exit 1
mkdir -p "$work/cases" "$work/home" || exit 1
work=$(cd "$work" && pwd) || exit 1

if [ -n "$native" ]; then
    export HOME="$work/home" USERPROFILE="$work/home" TMPDIR="$work" FROG_NO_CACHE=1
    batch=$work/run.log
else
    src=$work/src
    bash "$root/Tools/FrogCliSelfHost/tests/hosted_sources.sh" "$src" || exit 1
    batch=$src/hints_fix_boot.flet
fi

names=()
{
    [ -n "$native" ] || echo 'import Cli.Commands.{runCli};'
    for d in "$here"/hints/*/; do
        [ -f "$d/expected-output.txt" ] || [ -f "$d/expected-fixed.fletx" ] || [ -f "$d/fix-tocheck.txt" ] || continue
        name=$(basename "$d")
        names+=("$name")
        mkdir -p "$work/cases/$name" || exit 1
        ext=flet; [ -f "$d/failing.fletx" ] && ext=fletx
        cp "$d/failing.$ext" "$work/cases/$name/candidate.$ext" || exit 1
        for m in "$d"/*.moss; do
            [ -f "$m" ] || continue
            cp "$m" "$work/cases/$name/" || exit 1
        done
        if [ -n "$native" ]; then
            # Match the hosted driver's log. A repair left to check can exit 1; a timeout must fail.
            echo "=== $name"
            (cd "$work/cases/$name" && timeout 60 "$native" fix --no-cache "candidate.$ext") 2>&1
            status=$?
            echo "exit $status"
            if [ "$status" -gt 1 ]; then
                echo "frog fix exited $status for $name: $work/run.log" >&2
                exit 1
            fi
        else
            echo "print(\"=== $name\");"
            echo "print(\"exit \${runCli([\"fix\", \"$work/cases/$name/candidate.$ext\"])}\");"
        fi
    done
    if [ -n "$native" ]; then echo "=== end"; else echo 'print("=== end");'; fi
} > "$batch"
if [ -z "$native" ]; then
    (cd "$src" && USERPROFILE="$work/home" HOME="$work/home" timeout 660 "$frog" run --il hints_fix_boot.flet > "$work/run.log" 2>&1)
    grep -q '^=== end$' "$work/run.log" || { echo "the hosted frog fix did not finish: $work/run.log" >&2; tail -5 "$work/run.log" >&2; exit 1; }
fi

total=0; failed=0
for name in "${names[@]}"; do
    total=$((total + 1))
    out=$(awk -v s="=== $name" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log")
    if [ -n "$native" ]; then
        printf '%s\n' "$out" > "$work/cases/$name/fix.txt"
    else
        printf '%s\n' "$out" | sed "s#$work/cases/$name/candidate.flet#candidate.flet#g" > "$work/cases/$name/fix.txt"
    fi
    if [ -f "$here/hints/$name/fix-tocheck.txt" ]; then
        bad=0
        grep -q '^fixed ' "$work/cases/$name/fix.txt" && bad=1
        while IFS= read -r want; do
            grep -qxF -- "$want" "$work/cases/$name/fix.txt" || bad=1
        done < "$here/hints/$name/fix-tocheck.txt"
        if [ $bad -eq 0 ]; then echo "ok   $name (stays to check)"; else
            echo "FAIL $name: the repair should stay to check"; head -8 "$work/cases/$name/fix.txt" | sed 's/^/     /'
            failed=$((failed + 1))
        fi
        continue
    fi
    if ! printf '%s\n' "$out" | grep -q "compiles after [0-9]* repair" || ! printf '%s\n' "$out" | grep -qx "exit 0"; then
        echo "FAIL $name: frog fix did not make it compile"; printf '%s\n' "$out" | head -8 | sed 's/^/     /'
        failed=$((failed + 1)); continue
    fi
    if [ -f "$here/hints/$name/expected-fixed.fletx" ]; then
        if cmp -s "$here/hints/$name/expected-fixed.fletx" "$work/cases/$name/candidate.fletx"; then
            echo "ok   $name"
        else
            echo "FAIL $name: the repaired screen is not expected-fixed.fletx"
            diff "$here/hints/$name/expected-fixed.fletx" "$work/cases/$name/candidate.fletx" | head -6 | sed 's/^/     /'
            failed=$((failed + 1))
        fi
        continue
    fi
    if [ -n "$native" ]; then
        # Reuse one bundle folder. Never run a previous case's bundle after a failed build.
        if ! (cd "$work/cases/$name" &&
            timeout 60 "$native" build --no-cache --target web candidate.flet -o "$work/web" > build.txt 2>&1 &&
            timeout 60 node "$here/shortcuts_web.mjs" "$work/web/candidate.js" > run.txt 2>&1); then
            echo "FAIL $name: could not build or run the repaired program (see $work/cases/$name)"
            failed=$((failed + 1)); continue
        fi
    else
        (cd "$work/cases/$name" && timeout 60 "$frog" run candidate.flet > run.txt 2>&1)
    fi
    if cmp -s "$here/hints/$name/expected-output.txt" "$work/cases/$name/run.txt"; then
        echo "ok   $name"
    else
        echo "FAIL $name: the repaired program prints something else"
        diff "$here/hints/$name/expected-output.txt" "$work/cases/$name/run.txt" | head -6 | sed 's/^/     /'
        failed=$((failed + 1))
    fi
done
echo "$((total - failed)) of $total cases pass: certain repairs compile after frog fix and print their expected output, guards stay to check"
[ $failed -eq 0 ] && [ $total -gt 0 ]
