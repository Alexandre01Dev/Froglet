#!/usr/bin/env bash
# FROG="frog run" bash Tools/FletSelfHost/tests/froglet_grammar/structure.sh
# Set PROOF_LIST to an absolute path to a list of files relative to PROOF_INPUT (default: this checkout).
# Without a list, run accepted.cases and a small sample. Set PROOF_FAST=1 to also check the compiled grammar.
# The ordinary froglet_grammar.sh runs separately.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here/Kinds.flet" "$here/structure/structure.flet" "$here/../fast_parser/Same.flet" "$work/src/"
cat > "$work/src/project.pad" <<'PAD'
project structure {
    version = "0.1.0"
    froglet = "0.1"
    include std
    capabilities fs env process
    capability fs "/"
    capability env
    capability process "Resolve relative paths"
}
PAD
cd "$work/src"
export PROOF_ROOT="$root"
${FROG:-frog run} --entry main structure.flet
