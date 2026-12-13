#!/usr/bin/env bash
# End-to-end check of `import python` (Docs/froglet/python.md, "Python from Froglet"): runs Examples/FrogletPython on
# the VM and natively and compares each output with its expected.txt. Needs frog, a CPython 3 (FROGLET_PYTHON, else
# py -3 or python3) and, for the native run, clang.
#
#   scripts/test-import.sh [--vm-only]
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
example="$(cd "$here/../../Examples/FrogletPython" && pwd)"
expected="$(tr -d '\r' < "$example/expected.txt")"
modes=(vm native)
[ "${1:-}" = --vm-only ] && modes=(vm)
cd "$example"
for mode in "${modes[@]}"; do
    flags=()
    [ "$mode" = native ] && flags=(--native)
    output="$(frog run "${flags[@]}" main.flet 2>&1 | tr -d '\r' | grep -v '^ *\(·\|compiled natively\)' || true)"
    if [ "$output" != "$expected" ]; then
        echo "frogpython import ($mode): the output differs from expected.txt" >&2
        diff <(echo "$expected") <(echo "$output") >&2 || true
        exit 1
    fi
    echo "frogpython import ($mode): the example's $(echo "$expected" | wc -l) lines are as expected"
done
