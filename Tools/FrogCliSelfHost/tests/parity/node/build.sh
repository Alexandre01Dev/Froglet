#!/usr/bin/env bash
# Makes this tree's frog as a module Node runs, without a native build: about 25 s of processor time.
#
#   FROG=<a frog> bash Tools/FrogCliSelfHost/tests/parity/node/build.sh <work folder>
#
# FROG compiles it: a native frog of this version or later, or the `frog` this script left in a work folder. It leaves in
# <work folder> out/ (the module and the page runtime of this tree), frog.mjs, and frog, a script that starts them.
set -euo pipefail
frog=${FROG:?set FROG to a frog}
work=${1:?usage: build.sh <work folder>}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../../../.." && pwd)
mkdir -p "$work"; work=$(cd "$work" && pwd)
rm -rf "$work/src" "$work/new"
bash "$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp -R "$here/bridge" "$work/src/Bridge"
mv "$work/src/Bridge/main.flet" "$work/src/main.flet"
# The modules of the machine a page does not have, replaced by the bridge's.
node -e 'const fs = require("fs"), path = require("path"), root = process.argv[1];
for (const folder of fs.readdirSync(root)) if (fs.statSync(path.join(root, folder)).isDirectory() && folder != "Bridge" && folder != "Bundled")
    for (const name of fs.readdirSync(path.join(root, folder))) if (name.endsWith(".flet")) {
        const file = path.join(root, folder, name), text = fs.readFileSync(file, "utf8");
        const said = text.replace(/^include std\.(fs|env|process|cli|platform) as (\w+);/gm, `include "../Bridge/$1.flet" as $2;`);
        if (said != text) fs.writeFileSync(file, said);
    }' "$work/src"
printf 'project frogjs {\n    include std\n    capability system "frog on Node"\n    capability process "frog on Node"\n}\n' > "$work/src/project.pad"
(cd "$work/src" && FROG_REPO_ROOT="$root" "$frog" build --target web --keep-all main.flet -o "$work/new")
echo '{"type":"module"}' > "$work/new/package.json"
# The page runtime of this tree, whatever frog compiled, std.project answered by frog.mjs.
{ grep -v '^//' "$root/Froglet.Js/Web/froglet-lib.js"; grep -v '^//' "$root/Tools/FrogCliSelfHost/web/froglet-vm.js"; } |
    node -e 'let t = require("fs").readFileSync(0, "utf8"), n = 0;
t = t.replace(/"nativeproject\.available":.*?"run frog"\),/, () => { n++; return "\"nativeproject.available\":()=>true,\"nativeproject.ask\":(v,a)=>globalThis.$bridge(a),"; });
// The bridge answers lists and null through functions of std.project that return a String.
t = t.replace("if(F.rt<0)return v;", () => { n++; return "if(F.rt<0||/^(ask|pickFolder|call)$/.test(F.n))return v;"; });
if (n != 2) throw new Error("froglet-vm.js has another nativeproject, or checks a result elsewhere"); process.stdout.write(t);' > "$work/new/froglet-vm.js"
rm -rf "$work/out"; mv "$work/new" "$work/out"
{ grep -v '^//' "$root/Froglet.Js/Web/froglet-lib.js"; grep -v '^//' "$root/Tools/FrogCliSelfHost/web/froglet-vm.js"; } > "$work/runtime.js"
cp "$here/frog.mjs" "$work/frog.mjs"
printf '#!/bin/sh\nFROG_REPO_ROOT=${FROG_REPO_ROOT:-%s} exec node --stack-size=60000 %s/frog.mjs "$@"\n' "$root" "$work" > "$work/frog"
chmod +x "$work/frog"
echo "made $work/frog"
