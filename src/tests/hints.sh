#!/usr/bin/env bash
# The tests of the compiler's hints (Tools/FletSelfHost/Diagnostics/Hints.flet, step P3.4): each folder of tests/hints
# holds a failing program (failing.flet) and what the Froglet-written `frog check --format agent` prints for it
# (expected.txt). Runs them all in one process, hosted on the C# `frog run --il` of this repository, and exits 1 when
# a message differs.
#
#   Tools/FletSelfHost/tests/hints.sh [<work folder>]
set -u
here=$(cd "$(dirname "$0")" && pwd)
# The getChildren() overrides syntax_children.py generates must match the properties() they mirror.
py=$(command -v python3 || command -v py)
for file in Syntax/SyntaxNodes.flet Compilation/AsyncLowerer.flet; do
    "$py" "$here/syntax_children.py" "$here/../$file" --check || exit 1
done
work=${1:-$(mktemp -d "${TMPDIR:-/tmp}/hints.XXXXXX")}
exec "$here/q3_messages.sh" --cases "$here/hints" --out "$work/out" --work "$work/run" --check
