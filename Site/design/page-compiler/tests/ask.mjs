// What the page compiler answers about a place of a text (pageAsk), and that it compiles as another one does:
//   node --stack-size=8000 tests/ask.mjs <compiler.js> [<compiler.js to compare with> <folder of examples>]
import { readFileSync, readdirSync, existsSync } from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
const [mine, other, examples] = process.argv.slice(2), load = async (f) => (await import(pathToFileURL(path.resolve(f)).href)).call;
const call = await load(mine);
const cases = [
  ["class Frog {\n    var name: String;\n    init(name: String) { this.name = name; }\n    /// One jump.\n    fun jump(height: Int): Bool { return height > 2; }\n}\nconst kero = Frog(\"Kero\");\nkero.|", ["jump", "name"]],
  ["class Frog {\n    var jumps: Int = 0;\n    fun jump() { this.| }\n}", ["jumps", "jump"]],
  ["const names = [\"a\", \"b\"];\nprint(names.|);", ["length", "join", "map"]],
  ["enum Color { Red, Green }\nconst c = Color.|", ["Red", "Green"]],
  ["fun turn(radius: Float): Float { return 2.0 * radius; }\nprint(tu|);", ["turn"]],
  ["import std.math.{PI, sq|}", []],
  ["pri|", ["print"]],
  ["let x: |", ["Int", "String"]],
  ["include std.time as time;\ntime.|", []],
];
let bad = 0;
for (const [text, want] of cases) {
  const at = text.indexOf("|"), t = performance.now();
  call("pageAddFile", "/main.flet", text.replace("|", ""));
  const { items } = JSON.parse(call("pageAsk", "completion", "/main.flet", at)), names = items.map((i) => i.label), missing = want.filter((w) => !names.includes(w));
  if (missing.length) bad++;
  console.log(missing.length ? "MISSING " + missing : "ok", Math.round(performance.now() - t) + " ms", names.length, names.slice(0, 9).join(" "), JSON.stringify(items.find((i) => want.includes(i.label)) ?? null)?.slice(0, 160));
}
call("pageAddFile", "/main.flet", "fun turn(radius: Float): Float { return 2.0 * radius; }\nprint(turn());");
console.log("hover", call("pageAsk", "hover", "/main.flet", 65).slice(0, 200), "\nsignature", call("pageAsk", "signature", "/main.flet", 67).slice(0, 260));
if (other) {
  const old = await load(other), dirs = [];
  const walk = (d) => { if (existsSync(path.join(d, "main.flet")) || existsSync(path.join(d, "main.fletx"))) dirs.push(d); for (const e of readdirSync(d, { withFileTypes: true })) if (e.isDirectory()) walk(path.join(d, e.name)); };
  walk(examples); let same = 0, differ = [];
  const step = Math.max(1, Math.floor(dirs.length / 40));
  for (let i = 0; i < dirs.length; i += step) {
    const names = readdirSync(dirs[i]).filter((f) => /\.(fletx?|moss|html|css)$/.test(f)), entry = names.includes("main.fletx") ? "main.fletx" : "main.flet";
    const run = (c) => { for (const f of names) c("pageAddFile", "/" + f, readFileSync(path.join(dirs[i], f), "utf8")); let a; try { a = c("pageCompile", "/" + entry); a = JSON.stringify({ ...JSON.parse(a), times: 0 }); } catch (e) { a = String(e.message ?? e); c("pageKeepBodies", true); } for (const f of names) c("pageRemoveFile", "/" + f); return a; };
    if (run(call) === run(old)) same++; else differ.push(dirs[i]);
  }
  console.log(`${same} programs compiled the same, ${differ.length} not`, differ.slice(0, 5)); bad += differ.length;
}
process.exit(bad ? 1 : 0);
