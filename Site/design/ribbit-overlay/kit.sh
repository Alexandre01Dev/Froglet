#!/bin/bash
# Puts in one folder all that a page needs to change code in place with Ribbit, and to see what it draws: this folder's scripts,
# dist/ (build.sh makes it first), Froglet's compiler, a page to try it and README.md. READY has the version, and comes last.
#
#   ./kit.sh [folder]          ~/build/ribbit-kit without it. COMPILER: the folder of froglet-page.js; RIBBIT, COMMIT, FROG:
#                              those of build.sh, which is not run when SKIP=1
set -euo pipefail
export PATH=/opt/homebrew/bin:$PATH
here=$(cd "$(dirname "$0")" && pwd)
kit=${1:-$HOME/build/ribbit-kit}
compiler=${COMPILER:-$here/../page-compiler/dist}
if [ -z "${SKIP:-}" ]; then "$here/build.sh"; fi
version="$(date +%Y-%m-%d.%H%M) ribbit $(git -C "${RIBBIT:-$HOME/dev/alexandre/ribbit}" rev-parse --short "${COMMIT:-0d98f46d}") site $(git -C "$here" rev-parse --short HEAD)"
next=$(mktemp -d "${TMPDIR:-/tmp}/ribbit-kit.XXXXXX")
trap 'rm -rf "$next"' EXIT
cp "$here"/*.js "$here"/kit/* "$next/"
cp -R "$here/dist" "$next/dist"
mkdir "$next/froglet"
cp "$compiler"/*.js "$compiler"/*.json "$next/froglet/"
cp "$here/../../shell/fonts/JetBrainsMono-OFL.txt" "$next/dist/"
mkdir -p "$kit"
rm -f "$kit/READY"
rsync -a --delete --exclude READY "$next/" "$kit/"
echo "$version" > "$kit/READY"
echo "$kit: $version, $(du -sh "$kit" | cut -f1)"
