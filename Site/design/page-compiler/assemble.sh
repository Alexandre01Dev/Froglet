#!/bin/bash
# Lays out the sources of the page compiler: the front end of the Froglet compiler written in Froglet, as a commit of the
# repository has it, with this folder's src/ on top (the entry, and files and paths held in memory).
#
#   ./assemble.sh <commit> <output folder>          the folder is replaced
#
# The repository is read with git only (REPO, by default the checkout this folder is in).
set -euo pipefail
export PATH=/usr/bin:/bin:/opt/homebrew/bin:$PATH # the cp of the system: the one of coreutils reads a trailing slash another way
here=$(cd "$(dirname "$0")" && pwd)
repo=${REPO:-$(cd "$here/../.." && pwd)}
commit=$1; out=$2
raw=$(mktemp -d "${TMPDIR:-/tmp}/page-compiler.XXXXXX")
trap 'rm -rf "$raw"' EXIT
git -C "$repo" archive "$commit" Tools/FletSelfHost Tools/Ccmel/src/Host/Numbers.flet Tools/FrogCliSelfHost/src/Cli Tools/FrogCliSelfHost/web Froglet.Js/Web/froglet-lib.js | tar -x -C "$raw"
rm -rf "$out"; mkdir -p "$out/Cli" "$out/Host"
# 1. The compiler's modules.
for dir in "$raw"/Tools/FletSelfHost/*/; do
    name=$(basename "$dir")
    case "$name" in tests|build|bin|obj) continue ;; esac
    cp -R "$dir" "$out/$name"
done
rm -rf "$out/Diagnostics/data"
cp "$raw/Tools/FletSelfHost/CompileDriver.flet" "$raw/Tools/FletSelfHost/Driver.flet" "$out/"
# 2. Numbers read without the C runtime (the ones the self-hosted frog has), and what writes a page's module.
cp "$raw/Tools/Ccmel/src/Host/Numbers.flet" "$out/Host/Numbers.flet"
for f in PageWriter PageShake PageRuntime DefaultHostSurface; do cp "$raw/Tools/FrogCliSelfHost/src/Cli/$f.flet" "$out/Cli/"; done
#    The page also wants to know where each instruction it kept went, to give an error its line (src/main.flet, linesJson).
perl -0pi -e 's/(    newAt\.add\(count\);\n)(    List<Int> newFunction)/$1    lastPlaces = newAt;\n$2/ or die "PageWriter.flet: moduleJson has changed\n"; s/\n(\/\/\/ The module as the page runtime takes it)/\nList<Int> lastPlaces = [];\n\n\/\/\/ Where each instruction of the last module written by moduleJson went (one more than there are, at the end).\nexport fun instructionPlaces(): List<Int> {\n    return lastPlaces;\n}\n\n$1/ or die "PageWriter.flet: moduleJson is not there\n"' "$out/Cli/PageWriter.flet"
#    A page has no std.cli: the one line PageWriter says on standard error, of a file this folder does not write, is a print.
perl -0pi -e 's/\ninclude std\.cli as cli;// or die "PageWriter.flet: no std.cli\n"; s/\bcli\.eprint\(/print(/ or die "PageWriter.flet: no cli.eprint\n"; /\bcli\./ and die "PageWriter.flet: more of std.cli\n"' "$out/Cli/PageWriter.flet"
#    What an editor asks about a place of the text (src/main.flet, pageAsk): the modules of `frog lsp` that answer it.
for f in LspEditing LspSymbols LspNavigation LspDocuments LspJson Json; do cp "$raw/Tools/FrogCliSelfHost/src/Cli/$f.flet" "$out/Cli/"; done
# 3. This folder's own: the entry, files and paths in memory.
cp -R "$here/src/." "$out/"
echo "assembled $(git -C "$repo" rev-parse --short "$commit") into $out: $(find "$out" -name '*.flet' | wc -l | tr -d ' ') files, $(find "$out" -name '*.flet' -exec cat {} + | wc -c | tr -d ' ') bytes"
