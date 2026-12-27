#!/bin/bash
# Builds dist/: Ribbit's workbench for the web, with app/src as its host, and dist/small/: its editor alone, with app/small. Ribbit
# is read with git only, at one commit.
#
#   ./build.sh [frog]          FROG (or the argument): the frog written in Froglet; RIBBIT: its clone; COMMIT: which one,
#                              or "here" for the files of the clone as they are, while one works on them
#
# Ribbit's sources go in the stage's src/frogengine/, where `import frogengine.ribbit.…` finds them as modules of the
# project itself (frog-stable loads no package). ribbit.patch, if there is one, is what this build changes in them.
set -euo pipefail
export PATH=/opt/homebrew/bin:$PATH
here=$(cd "$(dirname "$0")" && pwd)
frog=${1:-${FROG:-$HOME/build/frog-main/frog}}
ribbit=${RIBBIT:-$HOME/dev/alexandre/ribbit}
commit=${COMMIT:-0d98f46d8601af0a0eab240bc7ddac5fc8115b30}
fonts=${FONTS:-$here/../../shell/fonts}
stage=$(mktemp -d "${TMPDIR:-/tmp}/ribbit-overlay.XXXXXX")
trap 'rm -rf "$stage"' EXIT

mkdir -p "$stage/src/frogengine"
if [ "$commit" = here ]; then tar -c -C "$ribbit" ribbit styles/ribbit.moss; else git -C "$ribbit" archive "$commit" ribbit styles/ribbit.moss; fi | tar -x -C "$stage/src/frogengine"
if [ -f "$here/ribbit.patch" ]; then patch -s -p1 -d "$stage/src/frogengine" < "$here/ribbit.patch"; fi
cp "$here/app/project.pad" "$stage/"
cp "$here"/app/src/*.flet "$here"/app/src/*.fletx "$here/app/src/index.html" "$stage/src/"
# dist/ carries froglet-vm.js, and lists its files by name. A frog that has no --no-direct-js writes that form by itself.
machine=; if "$frog" help build 2>/dev/null | grep -q -- --no-direct-js; then machine=--no-direct-js; fi
(cd "$stage" && FROG_NO_CACHE=1 "$frog" build --target web src -o "$stage/out" $machine)
cp "$here/app/small/index.html" "$here/app/small/small.fletx" "$stage/src/"
(cd "$stage" && FROG_NO_CACHE=1 "$frog" build --target web src -o "$stage/small" $machine)

rm -rf "$stage/dist"; mkdir "$stage/dist"
cp "$stage/out/index.html" "$stage/out/ide.js" "$stage/out/froglet-vm.js" "$stage/out/ribbit.css" "$here/app/src/frame.js" "$here/app/src/ide.css" "$stage/dist/"
cp "$fonts/jetbrains-mono-latin-400-normal.woff2" "$stage/dist/jetbrains-mono-400.woff2"
cp "$fonts/jetbrains-mono-latin-600-normal.woff2" "$stage/dist/jetbrains-mono-600.woff2"
cp "$fonts/JetBrainsMono-OFL.txt" "$stage/dist/"
mkdir "$stage/dist/small"
cp "$stage/small/index.html" "$stage/small/small.js" "$stage/small/froglet-vm.js" "$stage/small/ribbit.css" "$here/app/small/frame.js" "$here/app/small/small.css" "$stage/dist/small/"
mkdir -p "$here/dist"
rsync -a --delete "$stage/dist/" "$here/dist/"
node -e '
const fs = require("fs"), z = require("zlib"), dir = process.argv[1];
for (const part of ["", "/small"]) {
  let all = 0, small = 0;
  for (const name of fs.readdirSync(dir + part).filter((n) => /\.(js|css|html|woff2)$/.test(n))) {
    const data = fs.readFileSync(dir + part + "/" + name), br = name.endsWith(".woff2") ? data.length : z.brotliCompressSync(data).length;
    all += data.length; small += br;
    console.log(String(data.length).padStart(9), String(br).padStart(8), " " + (part + "/" + name).slice(1));
  }
  console.log(String(all).padStart(9), String(small).padStart(8), "  plain, Brotli");
}
' "$here/dist"
