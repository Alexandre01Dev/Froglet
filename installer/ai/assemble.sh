#!/bin/sh
# Assembles the folder an AI agent reads offline, from a checkout of the repository. The installers put it at
# ~/.frog/ai; build-release.sh puts it in each frog archive as ai/.
#
#   installer/ai/assemble.sh <checkout> <destination>
#
# The destination must not exist yet, or be empty. It receives:
#   README.md        installer/ai/README.md: what is here and the order to read it in
#   examples/        installer/ai/examples/: a web page with one screen and its style
#   text/            Tools/FrogletEvals/text/*.md: the rules, the examples, the interfaces
#   starters/        Tools/FrogletEvals/starters/: small runnable projects, by area
#   pack/            Tools/FrogletEvals/pack/, the lookup pack, when that folder exists
#
# POSIX sh: install.sh runs it too.
set -eu

[ $# -eq 2 ] || { echo "usage: assemble.sh <checkout> <destination>" >&2; exit 64; }
repo="$1"
dest="$2"
evals="$repo/Tools/FrogletEvals"
for needed in "$repo/installer/ai/README.md" "$repo/installer/ai/examples" "$evals/text" "$evals/starters"; do
    [ -e "$needed" ] || { echo "error: $needed not found: $repo is not a checkout of froglet" >&2; exit 66; }
done
if [ -e "$dest" ] && [ -n "$(ls -A "$dest" 2>/dev/null)" ]; then
    echo "error: $dest is not empty" >&2
    exit 73
fi

mkdir -p "$dest/text"
cp "$repo/installer/ai/README.md" "$dest/README.md"
cp -R "$repo/installer/ai/examples" "$dest/examples"
cp "$evals"/text/*.md "$dest/text/"
cp -R "$evals/starters" "$dest/starters"
if [ -d "$evals/pack" ]; then
    cp -R "$evals/pack" "$dest/pack"
fi
