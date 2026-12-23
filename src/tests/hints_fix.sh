#!/usr/bin/env bash
# Proves the certain repairs of the hint tests (Tools/FletSelfHost/tests/hints): every folder holding an
# expected-output.txt has a failing.flet whose hint is certain. The script copies each failing.flet, runs the
# Froglet-written `frog fix` on it (hosted on the C# `frog run --il`, one process for all, as Fix.sh does), checks that
# fix says the file compiles, then runs the repaired file with the C# `frog run` and compares what it prints with
# expected-output.txt: the repair is what the author meant. A folder holding fix-tocheck.txt instead is a guard: its repair must stay to check, so frog fix
# applies nothing ("fixed" is not printed) and prints each line of fix-tocheck.txt (the file read as candidate.flet).
# A screen (failing.fletx, read as candidate.fletx, with the folder's .moss files beside it) cannot be run by the C# frog:
# its certain repair is proved by `frog fix` saying it compiles and by the repaired file being expected-fixed.fletx.
#
#   Tools/FletSelfHost/tests/hints_fix.sh [<work folder>] [--frog <C# frog>]
#
# The C# frog must be built (dotnet build Tools/FrogCli -c Debug). Two to four minutes. Exit 0 when every case passes.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=""; frog=$root/Tools/FrogCli/bin/Debug/net10.0/frog
while [ $# -gt 0 ]; do
    case $1 in
        --frog) frog=$2; shift 2;;
        *) work=$1; shift;;
    esac
done
[ -n "$work" ] || work=$(mktemp -d "${TMPDIR:-/tmp}/hints_fix.XXXXXX")
[ -x "$frog" ] || { echo "no C# frog at $frog: dotnet build Tools/FrogCli -c Debug" >&2; exit 2; }
mkdir -p "$work"; work=$(cd "$work" && pwd)

# The CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does (as in Fix.sh).
src=$work/src
mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir" "$work/cases" "$work/home"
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

names=()
{
    echo 'import Cli.Commands.{runCli};'
    for d in "$here"/hints/*/; do
        [ -f "$d/expected-output.txt" ] || [ -f "$d/expected-fixed.fletx" ] || [ -f "$d/fix-tocheck.txt" ] || continue
        name=$(basename "$d")
        names+=("$name")
        mkdir -p "$work/cases/$name"
        ext=flet; [ -f "$d/failing.fletx" ] && ext=fletx
        cp "$d/failing.$ext" "$work/cases/$name/candidate.$ext"
        for m in "$d"/*.moss; do [ -f "$m" ] && cp "$m" "$work/cases/$name/"; done
        echo "print(\"=== $name\");"
        echo "print(\"exit \${runCli([\"fix\", \"$work/cases/$name/candidate.$ext\"])}\");"
    done
    echo 'print("=== end");'
} > "$src/hints_fix_boot.flet"
(cd "$src" && USERPROFILE="$work/home" HOME="$work/home" timeout 660 "$frog" run --il hints_fix_boot.flet > "$work/run.log" 2>&1)
grep -q '^=== end$' "$work/run.log" || { echo "the hosted frog fix did not finish: $work/run.log" >&2; tail -5 "$work/run.log" >&2; exit 1; }

total=0; failed=0
for name in "${names[@]}"; do
    total=$((total + 1))
    out=$(awk -v s="=== $name" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log")
    printf '%s\n' "$out" | sed "s#$work/cases/$name/candidate.flet#candidate.flet#g" > "$work/cases/$name/fix.txt"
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
    (cd "$work/cases/$name" && timeout 60 "$frog" run candidate.flet > run.txt 2>&1)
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
