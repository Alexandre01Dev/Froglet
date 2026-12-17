#!/usr/bin/env bash
# Chains of calls and the memo of inferExpressionType (Compilation/BytecodeCompiler.flet): inferring a call infers its
# receiver once per rule that looks at it, so a chain of n calls cost about ten to the n inferences until the types of
# calls and member accesses were remembered within one inference. Each program of tests/chains/ is built natively and
# run; what it prints and its exit code, or its diagnostics (error lines, the place each names, paths dropped) when it
# does not compile, must be its .expected file, which the compiler before the memo wrote. The shapes where a memo could
# go wrong: a lambda whose parameter types come from the expected type, calls resolved after an overload choice (one
# with no overload that fits), a receiver narrowed inside the same expression, a generic call fixed by a later
# argument, several errors in one chain, a lambda that does not type-check; and six chained calls, each program
# checked within a time limit (60 s; the chain of six took 55 s before the memo, under 1 s after).
#
#   bash Tools/FrogCliSelfHost/tests/InferenceChains.sh <native frog> <work folder>
#
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: InferenceChains.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
pass=0
total=0
for program in "$here"/chains/*.flet; do
    name=$(basename "$program" .flet)
    total=$((total + 1))
    rm -rf "$work/$name"
    mkdir -p "$work/$name"
    cp "$program" "$work/$name/$name.flet"
    (
        cd "$work/$name"
        if timeout 60 "$frog" build --native -o "$work/$name/program" "$name.flet" > build.log 2>&1; then
            ./program
            echo "exit $?"
        else
            grep -E "^(error|warning)|^ *--> " build.log | sed -e 's|--> .*/|--> |'
            echo "build failed"
        fi
    ) > "$work/$name/actual" 2>&1
    if cmp -s "$work/$name/actual" "$here/chains/$name.expected"; then
        pass=$((pass + 1))
        echo "ok   $name"
    else
        echo "FAIL $name"
        diff "$here/chains/$name.expected" "$work/$name/actual" | head -10
    fi
done
echo "$pass of $total checks pass"
[ "$pass" -eq "$total" ] || exit 1
