#!/usr/bin/env bash
# FROG="frog run" bash Tools/FletSelfHost/tests/moss_grammar.sh
# PROOF_INPUT: the checkout whose tracked .moss files to read. PROOF_LIST: a list of paths relative to it.
# GRAMMAR_FOLDER: an alternative folder of pieces. The example always uses the pieces shipped by this checkout.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
work=$(cd "$work" && pwd -P)
export PROOF_INPUT="${PROOF_INPUT:-$root}"
export PROOF_ROOT="$root" PROOF_EXAMPLE="$root/Examples/modular/moss-grammar"
export PROOF_GRAMMAR="${GRAMMAR_FOLDER:-$root/Tools/FletSelfHost/Bundled/froglet.grammar}"
export PROOF_OUTPUT="$work/pond.flet"
if [ -z "${PROOF_LIST:-}" ]; then
    export PROOF_LIST="$work/files.txt"
    git -C "$PROOF_INPUT" ls-files -- '*.moss' | while IFS= read -r path; do
        if [ -f "$PROOF_INPUT/$path" ]; then echo "$path"; fi
    done > "$PROOF_LIST"
fi
"$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here"/moss_grammar/*.flet "$here/fast_parser/Same.flet" "$work/src/"
cat > "$work/src/project.pad" <<'PAD'
project moss_grammar {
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
${FROG:-frog run} --entry main compare_moss.flet
# The frog running the test may predate grammar pieces. Give it the module lowered by the driver above.
cd "$work"
sed 's/"pond.palette"/"pond.flet"/' "$PROOF_EXAMPLE/main.flet" > main.flet
${FROG:-frog run} main.flet > actual.txt
diff -u "$here/moss_grammar/expected.txt" actual.txt
echo 'moss_grammar: ok'
