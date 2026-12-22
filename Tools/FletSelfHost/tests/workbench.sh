#!/usr/bin/env bash
# The language workbench written in Froglet (Tools/FletSelfHost/Workbench/) against what the C# one answers: grammars
# refused with the same problems, documents lowered to the same text, source map and diagnostics, token patterns that
# match the same length. The C# answers are recorded in workbench/ (record.py says from where), so no C# frog is asked.
#
#   FROG="<a frog, its arguments>" bash Tools/FletSelfHost/tests/workbench.sh [work folder]
#
# FROG runs the driver, `$CSFROG run --vm` when it is not set.
set -euo pipefail
frog=${FROG:-${CSFROG:?set FROG to a command that runs a .flet file, or CSFROG to the C# frog} run --vm}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here/workbench/main.flet" "$work/src/main.flet"
# The driver reads the repository and three variables; std.process is only what Host/FileSystem may ask a path from.
cat > "$work/src/project.pad" <<PAD
project workbench_test {
    version     = "0.1.0"
    froglet     = "0.1"
    include std
    capabilities fs env process
    capability process "The folder a relative path starts from"
    capability env
    capability fs "$root"
}
PAD
cd "$work/src"
# `frog run --entry` prints what main answers and ends with 0: the last line of the report says whether a case failed.
WORKBENCH_CASES="$here/workbench" WORKBENCH_ROOT="$root" $frog --entry main main.flet > "$work/report.txt" 2> "$work/errors.txt" || {
    code=$?
    cat "$work/report.txt"
    grep -A5 '^error' "$work/errors.txt" | head -60
    exit $code
}
grep -v '^[0-9]*$' "$work/report.txt"
grep -q '^[1-9][0-9]* passed, 0 failed$' "$work/report.txt"
