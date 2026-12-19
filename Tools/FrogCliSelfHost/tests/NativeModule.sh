#!/usr/bin/env bash
# The module a native build hands to FletLlvm's emitter in memory (Cli/NativeModule.flet) against the one written as
# bytecode and read back: with FROG_CHECK_NATIVE_MODULE=1, `frog build --native` emits the IR of the whole module and
# of every unit (--chunks 2: units of the stable layout) both ways and stops on the first difference. A few examples
# cover classes, enums, records, closures, errors, events declared in source, floats and lengths; then the frog's own
# tree when SELF=1 (a minute or more).
#
#   Tools/FrogCliSelfHost/tests/NativeModule.sh <frog> <work folder>
#
# Exit 0 when every build passes its check.
set -u
frog=${1:?usage: NativeModule.sh <frog> <work folder>}
work=${2:?usage: NativeModule.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_CHECK_NATIVE_MODULE=1 FROG_NO_CACHE=1
export FROG_JOBS="${FROG_JOBS:-4}"
passed=0
total=0
check() {
    # check <name> <entry file> [build options...]
    local name="$1" file="$2"
    shift 2
    total=$((total + 1))
    if "$frog" build --native --dev "$@" -o "$work/$name" "$file" > "$work/$name.log" 2>&1 &&
        grep -q "native module check: the whole module and its [0-9]* units give the same IR" "$work/$name.log"; then
        passed=$((passed + 1))
        echo "ok   $name: $(grep -o 'its [0-9]* units' "$work/$name.log")"
    else
        echo "FAIL $name: $(grep -E 'native module check|error' "$work/$name.log" | head -3 | tr '\n' ' ')"
    fi
}
for example in classes error_handling functions collections source_events casts control_flow; do
    check "$example" "$root/Examples/Froglet/$example.flet" --chunks 2
done
if [ "${SELF:-0}" = 1 ]; then
    bash "$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
    check frog "$work/src/main.flet" --entry main
fi
echo "$passed of $total builds give the same IR from the module made in memory"
[ "$passed" = "$total" ]
