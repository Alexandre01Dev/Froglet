#!/usr/bin/env bash
# The qwen compiler audit: runs run_engines.sh on every generated program that has no job folder yet, stopping before
# a time limit so that a call stays under ten minutes (start it again to resume), then prints compare.py's summary.
#
#   run_all.sh <programs folder> <jobs folder> [<seconds>]
# The programs folder holds <area>/<name>.flet (gen.py's programs/); a job folder is <jobs>/<name>/.
set -u
here=$(cd "$(dirname "$0")" && pwd)
programs=${1:?usage: run_all.sh <programs folder> <jobs folder> [seconds]}
jobs=${2:?usage: run_all.sh <programs folder> <jobs folder> [seconds]}
limit=${3:-540}
mkdir -p "$jobs"
start=$(date +%s); n=0; left=0
for p in "$programs"/*/*.flet; do
    [ -f "$p" ] || continue
    name=$(basename "$p" .flet)
    [ -f "$jobs/$name/.complete" ] && continue
    if [ $(( $(date +%s) - start )) -ge "$limit" ]; then left=$((left + 1)); continue; fi
    rm -rf "${jobs:?}/$name"
    bash "$here/run_engines.sh" "$p" "$jobs/$name" && touch "$jobs/$name/.complete"
    n=$((n + 1))
done
echo "ran $n programs; $left left for the next call"
python3 -I "$here/compare.py" "$jobs" --md "$jobs/../table.md" --tsv "$jobs/../table.tsv"
