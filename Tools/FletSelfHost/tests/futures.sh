#!/usr/bin/env bash
# std.future and what becomes of a Future on every engine (FROGLET_SPEC.md §10.1 to §10.3): each program
# Tools/FletLlvm/probes/futures-*.flet prints its .expected natively, on the web, on Java and on FletVm, and the module's
# text is the host surface's copy of it.
#
#   Tools/FletSelfHost/tests/futures.sh <native frog> <work folder> [<FletVm binary>]
#
# <FletVm binary>: `frog build --native Tools/FletVm/main.flet`; without it the FletVm engine is skipped, and said. node and
# java are looked for in PATH, JAVA names another java. One `FAIL` line per failing check; exit 0 when all pass.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: futures.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: futures.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
java=${JAVA:-java}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1"; head -8 "$work/diff"; fi
}
"$java" -version > /dev/null 2>&1 || { echo "skip Java: there is no java"; java=; }
[ -n "$fletvm" ] || echo "skip FletVm: no binary given"

for expected in "$root"/Tools/FletLlvm/probes/futures-*.expected; do
    probe=$(basename "$expected" .expected)
    cd "$work" && cp "$root/Tools/FletLlvm/probes/$probe.flet" .
    "$frog" run "$probe.flet" > got 2>&1
    check "$probe, native" got "$expected"
    rm -rf web
    "$frog" build --target web "$probe.flet" -o web > got 2>&1 && timeout 30 node "$here/shortcuts_web.mjs" "web/$probe.js" > got 2>&1
    check "$probe, web" got "$expected"
    if [ -n "$java" ]; then
        rm -f "$probe.jar"
        "$frog" build --target jvm "$probe.flet" -o "$probe.jar" > got 2>&1 && timeout 30 "$java" -jar "$probe.jar" > got 2>&1
        check "$probe, Java" got "$expected"
    fi
    if [ -n "$fletvm" ]; then
        "$frog" build --bytecode "$probe.flet" -o "$probe.fletbc" > got 2>&1 && FLETVM_FILE=$probe.fletbc timeout 30 "$fletvm" > got 2>&1
        check "$probe, FletVm" got "$expected"
    fi
done

# One line per field, a backslash doubled.
awk -F '\t' '$1 == "generatedSource" && $2 == "std.future" { sub(/^[^\t]*\t[^\t]*\t/, ""); gsub(/\t/, "\n"); gsub(/\\\\/, "\\"); print }' \
    "$root/Tools/FrogCliSelfHost/surface/cli-host-surface.txt" > got
check "std.future in the host surface" got "$root/Tools/FletSelfHost/Bundled/std.future/future.flet"
echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
