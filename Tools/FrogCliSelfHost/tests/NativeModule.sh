#!/usr/bin/env bash
# The module a native build hands to FletLlvm's emitter in memory (Cli/NativeModule.flet) against the one written as
# bytecode and read back: with FROG_CHECK_NATIVE_MODULE=1, `frog build --native` emits the IR of the whole module and
# of every unit (--chunks 2: units of the stable layout) both ways and stops on the first difference. A few examples
# cover classes, enums, records, closures, errors, events declared in source, floats and lengths; then the frog's own
# tree when SELF=1 (a minute or more). Last, a program large enough for its IR to be written on several threads
# (writeIr, Llvm/Ir/UnitShares.flet), built with one job and with eight: the same executable, byte for byte.
#
#   Tools/FrogCliSelfHost/tests/NativeModule.sh <frog> <work folder>
#
# Exit 0 when every build passes its check.
set -u
frog=${1:?usage: NativeModule.sh <frog> <work folder>}
work=${2:?usage: NativeModule.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
. "$root/Tools/FrogCliSelfHost/tests/same_program.sh"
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
# 600 functions that call one another, with texts, classes, closures and failures.
{
    cat <<'END'
class Item {
    var name: String = "item";
    var n: Int;
    init(n: Int) { this.n = n; }
    fun label(): String { return "${this.name} ${this.n}"; }
}
END
    for i in $(seq 1 600); do
        cat <<END
fun step$i(x: Int, names: List<String>): Int {
    var item = Item(x + $i);
    if (x % 7 == $((i % 7))) { names.add(item.label()); item.name = "step $((i % 5))"; }
    try { if (x < 0) { throw Error("NEG", "negative \${x}"); } } catch (e: Error) { names.add(e.message); }
    var add = (y: Int) => y + item.n * $i;
    return add(x) % 100003 + $([ "$i" -gt 1 ] && echo "step$((i - 1))(x % 50, names) % 11" || echo 1);
}
END
    done
    echo 'fun main() { List<String> names = []; print(step600(12, names), names.length); }'
} > "$work/threads.flet"
total=$((total + 1))
unset FROG_CHECK_NATIVE_MODULE
for jobs in 1 8; do
    FROG_JOBS=$jobs "$frog" build --native --dev --verbose --entry main -o "$work/threads" "$work/threads.flet" > "$work/threads$jobs.log" 2>&1
    cp "$work"/threads.exe "$work/threads$jobs" 2> /dev/null || cp "$work/threads" "$work/threads$jobs"
    rm -f "$work/threads" "$work/threads.exe"
done
if same_program "$work/threads1" "$work/threads8" && grep -q 'units written by [0-9]* threads' "$work/threads8.log" &&
    ! grep -q 'written again' "$work/threads8.log" && ! grep -q 'units written by' "$work/threads1.log"; then
    passed=$((passed + 1))
    echo "ok   threads: $(grep -o '[0-9]* units written by [0-9]* threads' "$work/threads8.log")"
else
    echo "FAIL threads: $(grep -hE 'threads|written again|error' "$work/threads1.log" "$work/threads8.log" | head -3 | tr '\n' ' ')"
fi
echo "$passed of $total builds give the same IR from the module made in memory"
[ "$passed" = "$total" ]
