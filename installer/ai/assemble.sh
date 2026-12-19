#!/bin/sh
# Assembles the folder an AI agent reads offline, from a checkout of the repository. The installers put it at
# ~/.frog/ai; build-release.sh puts it in each frog archive as ai/.
#
#   installer/ai/assemble.sh <checkout> <destination>
#
# The destination must not exist yet, or be empty. It receives:
#   README.md        installer/ai/README.md: what is here and the order to read it in
#   guarantees.md    Docs/froglet/guarantees.md: what a program that compiles is guaranteed, and what it is not
#   examples/        installer/ai/examples/: a web page with one screen and its style
#   text/            Tools/FrogletEvals/text/*.md: the rules, the examples, the interfaces
#   starters/        Tools/FrogletEvals/starters/: small runnable projects, by area
#   pack/            Tools/FrogletEvals/pack/, the lookup pack, when that folder exists
#   pack/examples/   the usage examples the pack names: <id>/solution.flet, prompt.md, and driver.flet when
#                    something calls the example. The pack names them by their folder in the repository, which an
#                    installed machine does not have, so its lines are rewritten to ~/.frog/ai/pack/...
#
# POSIX sh: install.sh runs it too.
set -eu

[ $# -eq 2 ] || { echo "usage: assemble.sh <checkout> <destination>" >&2; exit 64; }
repo="$1"
dest="$2"
evals="$repo/Tools/FrogletEvals"
for needed in "$repo/installer/ai/README.md" "$repo/installer/ai/examples" "$repo/Docs/froglet/guarantees.md" "$evals/text" "$evals/starters"; do
    [ -e "$needed" ] || { echo "error: $needed not found: $repo is not a checkout of froglet" >&2; exit 66; }
done
if [ -e "$dest" ] && [ -n "$(ls -A "$dest" 2>/dev/null)" ]; then
    echo "error: $dest is not empty" >&2
    exit 73
fi

mkdir -p "$dest/text"
cp "$repo/installer/ai/README.md" "$dest/README.md"
cp "$repo/Docs/froglet/guarantees.md" "$dest/guarantees.md"
cp -R "$repo/installer/ai/examples" "$dest/examples"
cp "$evals"/text/*.md "$dest/text/"
cp -R "$evals/starters" "$dest/starters"
if [ -d "$evals/pack" ]; then
    cp -R "$evals/pack" "$dest/pack"
    usage="$evals/suites/froglet-usage/tasks"
    if [ -d "$usage" ]; then
        for task in "$usage"/*/; do
            id=$(basename "$task")
            if [ -f "$task/solution.flet" ]; then
                mkdir -p "$dest/pack/examples/$id"
                for name in solution.flet prompt.md driver.flet; do
                    if [ -f "$task/$name" ]; then
                        cp "$task/$name" "$dest/pack/examples/$id/$name"
                    fi
                done
            fi
        done
        find "$dest/pack" -name '*.md' -type f ! -path '*/examples/*' | while IFS= read -r file; do
            sed -e 's#Tools/FrogletEvals/suites/froglet-usage/tasks/#~/.frog/ai/pack/examples/#g' \
                -e 's#Tools/FrogletEvals/pack/#~/.frog/ai/pack/#g' "$file" > "$file.tmp"
            mv "$file.tmp" "$file"
        done
    fi
fi
