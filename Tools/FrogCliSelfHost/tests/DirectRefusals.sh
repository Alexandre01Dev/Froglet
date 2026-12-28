#!/bin/bash
# bash Tools/FrogCliSelfHost/tests/DirectRefusals.sh [frog]: what --direct-js does not know is refused with an Error of code
# DIRECT, and the page then keeps bytecode and froglet-vm.js (Cli/Commands.flet, directOf). frog writes none of these modules
# today: they are written here by hand.
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd); frog=${1:-frog}; at=$(mktemp -d); trap 'rm -rf "$at"' EXIT
mkdir -p "$at/Cli/Direct" "$at/Host"
cp "$root"/Tools/FrogCliSelfHost/src/Cli/Direct/*.flet "$at/Cli/Direct/"; rm "$at/Cli/Direct/DirectBuild.flet"
cp "$root/Tools/FrogCliSelfHost/src/Cli/Json.flet" "$at/Cli/"; cp "$root"/Tools/FletSelfHost/Host/{Chars,UnicodeTables}.flet "$at/Host/"
{ sed '/^\/\//d' "$root/Froglet.Js/Web/froglet-lib.js"; sed '/^\/\//d' "$root/Tools/FrogCliSelfHost/web/froglet-vm.js"; } > "$at/runtime.js"
printf 'project refusals {\n    include std\n    capability fs "."\n}\n' > "$at/project.pad"
cat > "$at/main.flet" <<'FLET'
import Cli.Direct.DirectPage.{writeDirectPage, PageExport};
include std.fs as fs;
const runtime = fs.readText("runtime.js");
fun tried(what: String, ops: String, code: String, consts: String) {
    List<PageExport> none = [];
    Map<String, String> templates = {};
    const module = "{\"ops\":[" + ops + "],\"globals\":0,\"top\":0,\"topLocals\":0,\"app\":-1,\"start\":-1,\"natives\":{\"0\":\"std.now\"},\"records\":[],\"enums\":[],\"classes\":[],\"consts\":[" + consts + "],\"funcs\":[],\"code\":[" + code + "]}";
    try { print(what + ": written, " + (if (writeDirectPage(module, runtime, templates, none).contains("export")) "a module" else "nothing")); }
    catch (error: Error) { print(what + ": " + error.code + " " + error.message); }
}
tried("a constant", "\"LoadConstant\",\"Pop\",\"Halt\"", "0,0,0,1,0,0,2,0,0", "1");
tried("an instruction", "\"CallExtern\",\"Pop\",\"Halt\"", "0,0,0,1,0,0,2,0,0", "1");
tried("a loop with two ways in", "\"CallNative\",\"JumpIfFalse\",\"Halt\"", "0,0,0,1,4,0,0,0,0,1,6,0,0,0,0,1,2,0,2,0,0", "1");
tried("a text", "\"LoadConstant\",\"Pop\",\"Halt\"", "0,0,0,1,0,0,2,0,0", "\"a\\fb\"");
FLET
got=$(cd "$at" && "$frog" run main.flet)
want='a constant: written, a module
an instruction: DIRECT a call of a function of a native library (extern)
a loop with two ways in: DIRECT jumps that do not nest
a text: DIRECT a text of the module cannot be read back'
if [ "$got" != "$want" ]; then printf 'expected:\n%s\ngot:\n%s\n' "$want" "$got"; exit 1; fi
echo "what is not known is refused: 3 of 3"
