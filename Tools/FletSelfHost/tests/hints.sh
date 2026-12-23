#!/usr/bin/env bash
# The tests of the compiler's hints (Tools/FletSelfHost/Diagnostics/Hints.flet, step P3.4): each folder of tests/hints
# holds a failing program (failing.flet) and what the Froglet-written `frog check --format agent` prints for it
# (expected.txt). Runs them all in one process, hosted on the C# `frog run --il` of this repository, and exits 1 when
# a message differs.
#
#   Tools/FletSelfHost/tests/hints.sh [<work folder>]
#   Tools/FletSelfHost/tests/hints.sh --native <frog> [<work folder>]   # a native frog instead: no C# frog, a minute or two
set -u
native=""; if [ "${1:-}" = "--native" ]; then native=$(cd "$(dirname "$2")" && pwd)/$(basename "$2"); shift 2; fi
here=$(cd "$(dirname "$0")" && pwd)
# The getChildren() overrides syntax_children.py generates must match the properties() they mirror.
py=$(command -v python3 || command -v py)
for file in Syntax/SyntaxNodes.flet Compilation/AsyncLowerer.flet; do
    "$py" "$here/syntax_children.py" "$here/../$file" --check || exit 1
done
work=${1:-$(mktemp -d "${TMPDIR:-/tmp}/hints.XXXXXX")}
if [ -n "$native" ]; then
    total=0; failed=0
    mkdir -p "$work/home"
    for d in "$here"/hints/*/; do
        name=$(basename "$d"); ext=flet; [ -f "$d/failing.fletx" ] && ext=fletx
        [ -f "$d/failing.$ext" ] && [ -f "$d/expected.txt" ] || continue
        total=$((total + 1))
        mkdir -p "$work/$name"
        cp "$d/failing.$ext" "$work/$name/candidate.$ext"
        for m in "$d"/*.moss; do [ -f "$m" ] && cp "$m" "$work/$name/"; done
        format=agent; [ -f "$d/format.txt" ] && format=$(tr -d '[:space:]' < "$d/format.txt")
        HOME="$work/home" USERPROFILE="$work/home" "$native" check --no-fix --format "$format" "$work/$name/candidate.$ext" 2>&1 |
            sed -e "s#$work/$name/##g" > "$work/$name.txt"
        if ! cmp -s "$d/expected.txt" "$work/$name.txt"; then
            failed=$((failed + 1))
            echo "FAIL $name"; diff "$d/expected.txt" "$work/$name.txt" | head -8
        fi
    done
    echo "$((total - failed)) of $total hint tests print their expected message"
    [ $failed -eq 0 ] && [ $total -gt 0 ]
    exit $?
fi
exec "$here/q3_messages.sh" --cases "$here/hints" --out "$work/out" --work "$work/run" --check
