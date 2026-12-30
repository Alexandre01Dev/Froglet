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
for f in LspEditing LspSymbols LspNavigation LspDocuments LspJson LspModules LspOverloads LspTypes LspNames LspReplacements \
    LspLanguageFiles LspLowered DocTags Json; do cp "$raw/Tools/FrogCliSelfHost/src/Cli/$f.flet" "$out/Cli/"; done
# Only the editor helpers used by the page. Native tool discovery and external processes are unavailable here.
cli="$raw/Tools/FrogCliSelfHost/src/Cli"
sed -n '/^export fun plural(/,/^}/p' "$cli/Install.flet" > "$out/Cli/Install.flet"
{
    echo 'import Diagnostics.FixTable.{isWordChar};'
    echo 'import Host.InputLog.{Observation};'
    echo 'import Host.Files.{observesTheSame};'
    sed -n '/^export fun stillObserved(/,/^}/p; /^fun isWordAt(/,/^}/p; /^export fun wordIn(/,/^}/p' "$cli/LspForeign.flet"
} > "$out/Cli/LspForeign.flet"
# Virtual project files only, including metadata. The page has no access to the computer's file system.
perl -0pi -e 's/include std\.fs as fs;/import Host.PageMetadata.{pageExists, pageBytes, pageNames, pageText};/ or die "CSharpMetadata: imports changed\n"; s/\bfs\.exists\(/pageExists(/g; s/\bfs\.readBytes\(/pageBytes(/g; s/\bfs\.readText\(/pageText(/g; s/\bfs\.list\(/pageNames(/g; /\bfs\./ and die "CSharpMetadata: unmatched read\n"' "$out/Foreign/CSharpMetadata.flet"
# The pieces of grammar shipped with frog (core.fgram and the others), as texts: Tools/FrogCliSelfHost/assemble.sh does the same for the
# command line. Without them, a language of the page cannot use the operations of `core`.
python3 -I - "$raw/Tools/FletSelfHost/Bundled/froglet.grammar" "$out/Workbench/ShippedPieces.flet" <<'PIECES'
import json, pathlib, sys
root, target = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
pieces = sorted((f.name, f) for f in root.rglob("*.fgram"))
names = [name for name, _ in pieces]
if not names or len(set(names)) != len(names): sys.exit("froglet.grammar: no piece, or the same name twice")
text = lambda value: json.dumps(value, ensure_ascii=False).replace("$", "\\$")
case = lambda name, value: f"    if (name == {text(name)}) {{ return {text(value)}; }}\n"
target.write_text("// Written by assemble.sh from Bundled/froglet.grammar/.\n"
    + "export fun shippedPiece(name: String): String? {\n" + "".join(case(n, f.read_text("utf-8-sig")) for n, f in pieces) + "    return null;\n}\n"
    + "export fun shippedPiecePath(name: String): String? {\n" + "".join(case(n, f.relative_to(root).as_posix()) for n, f in pieces) + "    return null;\n}\n"
    + "export fun shippedPieceNames(): List<String> { return [" + ", ".join(map(text, names)) + "]; }\n", "utf-8")
PIECES
# 3. This folder's own: the entry, files and paths in memory.
cp -R "$here/src/." "$out/"
echo "assembled $(git -C "$repo" rev-parse --short "$commit") into $out: $(find "$out" -name '*.flet' | wc -l | tr -d ' ') files, $(find "$out" -name '*.flet' -exec cat {} + | wc -c | tr -d ' ') bytes"
