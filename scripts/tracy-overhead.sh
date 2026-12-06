#!/usr/bin/env bash
# What the Tracy instrumentation costs: Examples/Froglet/tracy/overhead.flet built without the switch, with it, and
# with it while Tracy's capture tool records, each run five times; the best wall time of each, and the cost per
# zone. The numbers in Docs/froglet/tracy.md come from this script.
#
#   scripts/tracy-overhead.sh <frog> <tracy-capture>
#
# Needs FROG_TRACY_DIR or the network, as frog diagnose does.
set -euo pipefail

frog=${1:?usage: scripts/tracy-overhead.sh <frog> <tracy-capture>}
capture=${2:?usage: scripts/tracy-overhead.sh <frog> <tracy-capture>}
root=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

calc() { awk "BEGIN { print ($1) }"; }

# One cache per build, so that each holds exactly one program.
build() { # <name> <program> <options...>
    local name=$1 program=$2; shift 2
    FROG_HOME="$work/$name" "$frog" run "$program" --native --plain "$@" >/dev/null 2>"$work/$name.log" \
        || { cat "$work/$name.log" >&2; exit 1; }
    ls "$work/$name"/cache/native/*/program
}

best() { # <runs> <command...>: the best wall time, in seconds
    local runs=$1; shift
    local best=
    for _ in $(seq "$runs"); do
        local start end
        start=$(date +%s.%N)
        "$@" >/dev/null
        end=$(date +%s.%N)
        local took
        took=$(calc "$end - $start")
        if [ -z "$best" ] || [ "$(calc "$took < $best")" = 1 ]; then best=$took; fi
    done
    printf '%.3f' "$best"
}

captured() { # <binary> <stack depth label>: one run under the capture tool; prints the wall time of the program
    local binary=$1 port=$((20000 + RANDOM % 20000))
    "$capture" -o "$work/bench.tracy" -a 127.0.0.1 -p "$port" -f >/dev/null 2>&1 &
    local pid=$!
    local start end
    start=$(date +%s.%N)
    TRACY_PORT=$port TRACY_NO_EXIT=1 "$binary" >/dev/null
    end=$(date +%s.%N)
    wait "$pid" || true
    calc "$end - $start"
}

bench="$root/Examples/Froglet/tracy/overhead.flet"
# A program that does nothing: what the profiler costs before the first zone (its start, its timer calibration).
printf 'fun main(): Int { return 0; }\n' > "$work/empty.flet"
off=$(build off "$bench")
on=$(build on "$bench" --tracy)
nostack=$(build nostack "$bench" --tracy --stack-depth 0)
empty_off=$(build empty-off "$work/empty.flet")
empty_on=$(build empty-on "$work/empty.flet" --tracy)
t_empty_off=$(best 5 "$empty_off")
t_empty_on=$(best 5 "$empty_on")

t_off=$(best 5 "$off")
t_on=$(best 5 "$on")
t_nostack=$(best 5 "$nostack")
t_captured=
for _ in 1 2 3; do
    took=$(captured "$on")
    if [ -z "$t_captured" ] || [ "$(calc "$took < $t_captured")" = 1 ]; then t_captured=$took; fi
done
t_captured=$(printf '%.3f' "$t_captured")
size=$(stat -c %s "$work/bench.tracy" 2>/dev/null || stat -f %z "$work/bench.tracy")

# fib(30) makes 2,692,537 calls; allocate, loop, main and the top level are one zone each.
zones=2692541
echo "build                                   wall (s)   vs off"
printf 'off (frog run --native)                 %8s   1.00x\n' "$t_off"
printf 'on, nothing connected, stacks 16        %8s   %.2fx\n' "$t_on" "$(calc "$t_on / $t_off")"
printf 'on, nothing connected, stacks off       %8s   %.2fx\n' "$t_nostack" "$(calc "$t_nostack / $t_off")"
printf 'on, captured (to the end of the send)   %8s   %.2fx\n' "$t_captured" "$(calc "$t_captured / $t_off")"
printf 'an empty program: off %s s, on %s s: the profiler itself costs %.0f ms per run\n' "$t_empty_off" "$t_empty_on" \
    "$(calc "($t_empty_on - $t_empty_off) * 1000")"
printf 'per zone, that start left out, stacks off: %.1f ns (%d zones)\n' \
    "$(calc "(($t_nostack - $t_empty_on) - ($t_off - $t_empty_off)) * 1000000000 / $zones")" "$zones"
printf 'capture file: %d bytes\n' "$size"
echo "binaries: off $(stat -c %s "$off"), on $(stat -c %s "$on") bytes"
