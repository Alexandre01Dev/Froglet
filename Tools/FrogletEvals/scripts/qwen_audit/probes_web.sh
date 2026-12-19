#!/usr/bin/env bash
# The qwen compiler audit, side check: the backend probes (Tools/FletSelfHost/tests/backends/probes) on the web target,
# a column tests/backends/table.sh does not have. Each probe runs through run_engines.sh (ENGINES=web, sandboxed) and
# its output is compared with the probe's .expected (the C# VM's). Prints one line per probe that differs, then a count.
#
#   probes_web.sh <work folder> [<seconds>]      resumable: a probe already done is not run again
set -u
here=$(cd "$(dirname "$0")" && pwd)
probes=$(cd "$here/../../../FletSelfHost/tests/backends/probes" && pwd)
work=${1:?usage: probes_web.sh <work folder> [seconds]}
limit=${2:-540}
mkdir -p "$work"
start=$(date +%s); same=0; differ=0; left=0
for f in "$probes"/*.flet; do
    p=$(basename "$f" .flet)
    if [ ! -f "$work/$p/.complete" ]; then
        if [ $(( $(date +%s) - start )) -ge "$limit" ]; then left=$((left + 1)); continue; fi
        rm -rf "${work:?}/$p"
        ENGINES=web bash "$here/run_engines.sh" "$f" "$work/$p" && touch "$work/$p/.complete"
    fi
    if cmp -s "$probes/$p.expected" "$work/$p/web.txt"; then same=$((same + 1))
    else
        differ=$((differ + 1))
        echo "$p: $(cat "$work/$p/web.cell"): $(diff "$probes/$p.expected" "$work/$p/web.txt" | grep -m2 '^[<>]' | tr '\n' ' ' | cut -c1-200)"
    fi
done
echo "web: $same same, $differ differ, $left not run yet"
