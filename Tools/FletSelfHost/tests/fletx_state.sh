#!/usr/bin/env bash
# FROG="<command to run a .flet file>" bash Tools/FletSelfHost/tests/fletx_state.sh [work folder]
# PROOF_LIST optionally names a list of accepted .fletx files, one path per line under PROOF_ROOT.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
mkdir -p "$work"
mkdir "$work/src" "$work/src/Host"
work=$(cd "$work" && pwd -P)
host=${FLETX_HOST:-$root}/Tools
for folder in Diagnostics Extensions Foreign Hosting Lexing Moss Parsing ProjectSystem Runtime Syntax Text; do
    ln -s "$host/FletSelfHost/$folder" "$work/src/$folder"
done
ln -s "$here/../Workbench" "$work/src/Workbench"
cp "$host"/FletSelfHost/Host/*.flet "$work/src/Host/"
cp "$host"/Ccmel/src/Host/Numbers.flet "$work/src/Host/"
cp "$host"/FrogCliSelfHost/src/Host/*.flet "$work/src/Host/"
cp "$here/fletx_state/main.flet" "$work/src/"
cat > "$work/src/project.pad" <<'PAD'
project fletx_state {
    include std
    capability process "The folder a relative path starts from"
    capability env
    capability fs "/"
}
PAD
export PROOF_ROOT=${PROOF_ROOT:-$root}
export GRAMMAR_FOLDER=${GRAMMAR_FOLDER:-$root/Tools/FletSelfHost/Bundled/froglet.grammar}
cd "$work/src"
${FROG:?set FROG to a command that runs a .flet file} --entry main main.flet | tee "$work/results.txt"
grep -q '^fletx_state: .* checked, 0 failed$' "$work/results.txt"
