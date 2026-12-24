#!/usr/bin/env bash
# `frog bundled`, `frog doc std.x`, `frog info std.x` and `frog trace` in the frog written in Froglet, against the C# frog's
# answers (tests/cli/catalog.txt).
#
#   Tools/FrogCliSelfHost/tests/CliCatalog.sh <frog> <work folder> [--write]       (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" catalog "$@"

f bundled
f bundled list --json
f bundled export
f bundled frob
f bundled export --output out
f bundled export --output out
shows out/bundled.json
tree out
f doc std.fs
f doc std.nope
f doc froglet.zzz
f info std.json
f show std.http --json
f info
f info a b

export FROG_TRACE_DIR=$work/traces
f trace
f trace pond
report() { mkdir -p "$FROG_TRACE_DIR/$1"; : > "$FROG_TRACE_DIR/$1/.frog-trace-report"; printf '# %s\n\nslow frame\n\n' "$1" > "$FROG_TRACE_DIR/$1/resume.md"; }
report pond-20261201-101500
report pond-20261201-101500-2
report pond-20261130-235959
report Lake-20260228-000000
report lake-20260131-120000-10
report lake-20260131-120000-9
mkdir -p "$FROG_TRACE_DIR/other-20270101-000000"
f trace
f trace --list
f trace lake --list
f trace LAKE
f trace a b
rm "$FROG_TRACE_DIR/pond-20261201-101500-2/resume.md"
f trace nothing
finish
