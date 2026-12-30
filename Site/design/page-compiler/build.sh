#!/bin/bash
# Builds what a page needs to compile and run Froglet with no server, and the real `frog` for a terminal in a page.
#
#   ./build.sh <commit> <frog> <ai folder> <work folder> <out folder>
#
#   commit      the frog to put in the page. It must have the page runtime of claude/parite-frog-33e3df (Set, type keys)
#   frog        a native frog that can `build --target web`: it compiles the first page compiler
#   ai folder   what the installer lays out at ~/.frog/ai (rules, lookup pack, starters)
#   work folder is written over; the out folder gets:
#     froglet-page.js, froglet-compiler.js, compiler.js, froglet-run.js      compile() and run(), for the examples
#     frog-cli.js, frog-worker.js, frog-disk.js, frog.js, frog-home.json     the command line
#
# About two minutes of processor time and 400 MB. The repository is read with git only (REPO).
set -euo pipefail
export PATH=/opt/homebrew/bin:$PATH
here=$(cd "$(dirname "$0")" && pwd); repo=${REPO:-$(cd "$here/../.." && pwd)}
commit=$1; frog=$2; ai=$3; work=$4; out=$5
mkdir -p "$work" "$out"; work=$(cd "$work" && pwd); out=$(cd "$out" && pwd)
export USERPROFILE=$work/home; mkdir -p "$USERPROFILE"
say() { echo "[$(date +%H:%M:%S)] $*"; }

say "the page runtime"
git -C "$repo" show "$commit:Froglet.Js/Web/froglet-lib.js" > "$work/lib.js"
git -C "$repo" show "$commit:Tools/FrogCliSelfHost/web/froglet-vm.js" > "$work/vm.js"
node "$here/runtime.mjs" "$work/lib.js" "$work/vm.js" "$work/runtime.mjs"
node "$here/runtime.mjs" "$work/lib.js" "$work/vm.js" "$out/froglet-run.js" --page

say "the page compiler"
"$here/assemble.sh" "$commit" "$work/compiler-src"
# stage1.mjs reads the module's bytecode. A frog that has no --no-direct-js writes it by itself.
machine=; if [[ "$("$frog" help build 2>/dev/null)" == *--no-direct-js* ]]; then machine=--no-direct-js; fi
"$frog" build --target web "$work/compiler-src/main.flet" -o "$work/compiler-web" $machine > "$work/compiler-web.txt" 2>&1 || { tail -20 "$work/compiler-web.txt"; exit 1; }
node "$here/stage1.mjs" "$work/compiler-web/page_compiler.js" "$work/compiler-src" "$work/compiler.json"
node "$here/translate.mjs" "$work/compiler.json" "$work/runtime.mjs" "$work/compiler.mjs"
cp "$work/compiler.mjs" "$out/compiler.js"
cp "$here"/page/*.js "$here/page/index.html" "$out/"

say "the command line, compiled by the page compiler"
rm -rf "$work/tree" "$work/cli-src"; mkdir -p "$work/tree"
git -C "$repo" archive "$commit" Examples/modular/kernels/froglet.kernel Tools/FrogCliSelfHost Tools/FletSelfHost Tools/Ccmel Tools/FletLlvm Tools/FletJvm Tools/FletVm | tar -x -C "$work/tree"
(cd "$work/tree" && bash Tools/FrogCliSelfHost/assemble.sh "$work/cli-src" > "$work/cli-src.txt" 2>&1) || { tail -20 "$work/cli-src.txt"; exit 1; }
node "$here/cli/overlay.mjs" "$work/cli-src"
node --stack-size=8000 "$here/cli/compile.mjs" "$work/compiler.mjs" "$work/cli-src" "$work/cli.json" | cut -c1-200
node "$here/translate.mjs" "$work/cli.json" "$work/runtime.mjs" "$out/frog.js" --call main,pageHold,pageHeldHost,pageGiveBack,pagePlatformText --host "$here/cli/host.js" --no-async
node "$here/cli/home.mjs" "$ai" "$out/frog-home.json"
cp "$here/cli/frog-cli.js" "$out/frog-cli.js"; cp "$here/cli/worker.js" "$out/frog-worker.js"; cp "$here/cli/disk.js" "$out/frog-disk.js"; cp "$here/cli/terminal.html" "$out/terminal.html"

say "a first try"
mkdir -p "$work/try"; printf 'let frogs = ["Lily", "Mint"];\nfor (const frog of frogs) {\n    console.log("Hello, " + frog);\n}\n' > "$work/try/main.flet"
node --stack-size=4000 "$here/tests/cli.mjs" "$out" --dir "$work/try" -- check main.flet -- run main.flet -- new pond | tee "$work/smoke.log" | cut -c1-160
[ "$(grep -c '^(code 0,' "$work/smoke.log")" -eq 3 ] || { echo "A command failed"; exit 1; }
node --stack-size=8000 "$here/tests/ask.mjs" "$out/compiler.js"
say "done: $(du -sh "$out" | cut -f1) in $out"
