#!/usr/bin/env bash
# A short probe of the self-compilation's front end: how far a frog gets through the function bodies of the assembled
# tree in a few seconds, instead of a full build. `frog build --bytecode --verbose` prints a progress line about once
# a second while it checks the bodies ("  bodies N of M, <file>, <seconds> s"); the probe stops the build after
# <seconds> and reports the last one, or the full count and time when the build ends first. No cache is used
# (FROG_NO_CACHE=1). Compare two frogs at a similar load: the load is printed too.
#
#   bash Tools/FrogCliSelfHost/tests/CompileProbe.sh <frog> <seconds> [work folder]
#
# The tree is assembled from this repository into <work folder>/src (default: a new folder under /tmp). Last line:
# "N of M function bodies in S s" (S counted from the start of the bodies, after the module graph and declarations).
set -u
usage="usage: CompileProbe.sh <frog> <seconds> [work folder]"
frog=${1:?$usage}
seconds=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
work=${3:-$(mktemp -d /tmp/compile-probe.XXXXXX)}
mkdir -p "$work"
bash "$here/../assemble.sh" "$work/src" > /dev/null
load=$(cut -d' ' -f1 /proc/loadavg 2>/dev/null || echo "?")
started=$(date +%s%N)
FROG_NO_CACHE=1 USERPROFILE="$work/home" timeout "$seconds" "$frog" build --bytecode --verbose --entry main \
    -o "$work/probe.fletbc" "$work/src/main.flet" > "$work/probe.log" 2>&1
elapsed=$(( ($(date +%s%N) - started) / 1000000 ))
echo "load $load at the start, $elapsed ms in all"
grep -E "^    modules read|^      declarations" "$work/probe.log"
done_line=$(grep -E "^      function bodies checked and emitted" "$work/probe.log" | tail -1)
if [ -n "$done_line" ]; then
    # "function bodies checked and emitted (M): T"
    total=$(echo "$done_line" | sed -E 's/.*\(([0-9]+)\): ([0-9.]+).*/\1/')
    time=$(echo "$done_line" | sed -E 's/.*\(([0-9]+)\): ([0-9.]+).*/\2/')
    printf '%s of %s function bodies in %.1f s\n' "$total" "$total" "$time"
else
    last=$(grep -E "^  bodies [0-9]+ of [0-9]+" "$work/probe.log" | tail -1)
    if [ -z "$last" ]; then
        echo "0 of ? function bodies in $seconds s (the bodies were not reached, or this frog prints no progress)"
        exit 1
    fi
    n=$(echo "$last" | sed -E 's/^  bodies ([0-9]+) of ([0-9]+), .*, ([0-9.]+) s$/\1/')
    m=$(echo "$last" | sed -E 's/^  bodies ([0-9]+) of ([0-9]+), .*, ([0-9.]+) s$/\2/')
    s=$(echo "$last" | sed -E 's/^  bodies ([0-9]+) of ([0-9]+), .*, ([0-9.]+) s$/\3/')
    echo "stopped in $(echo "$last" | sed -E 's/^  bodies [0-9]+ of [0-9]+, (.*), [0-9.]+ s$/\1/')"
    printf '%s of %s function bodies in %.1f s\n' "$n" "$m" "$s"
fi
