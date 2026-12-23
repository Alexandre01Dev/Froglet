// Repairs the module of a program that uses what the frog of 22 December writes wrongly for the web. Needed for the
// first build only: once the page compiler has compiled itself, its own page writer is right (build.sh).
//
//   node stage1.mjs <built .js> <sources folder> <out.json>
//
//   - a class's field declared `var names: Set<String>;` starts as an empty Set; that frog writes null
//     (Cli/PageWriter.flet, classJson; repaired by 2e905558). The declarations are read from the sources.
//   - a record carries the key of its type, which `is` and `as` compare (claude/parite-frog-33e3df); that frog leaves it
//     out. The key is read from the type names the module tests: "\x1f<key>\x1e<name>".
import { readFileSync, writeFileSync, readdirSync } from "node:fs";
import path from "node:path";
const [builtPath, sources, outPath] = process.argv.slice(2);
const text = readFileSync(builtPath, "utf8");
const M = JSON.parse(text.slice(text.indexOf("run(") + 4, text.lastIndexOf(");")));

const setFields = new Map(); // class -> names of its fields of type Set<...>
const walk = (dir) => readdirSync(dir, { withFileTypes: true }).flatMap((e) => e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith(".flet") ? [path.join(dir, e.name)] : []);
for (const file of walk(sources)) {
  let cls = null;
  for (const line of readFileSync(file, "utf8").split("\n")) {
    const c = /^(?:export )?(?:abstract )?class (\w+)/.exec(line);
    if (c) cls = c[1];
    else if (line === "}") cls = null;
    const f = /^\s+(?:private )?var (\w+): Set<\w+>;/.exec(line);
    if (f && cls) (setFields.get(cls) ?? setFields.set(cls, new Set).get(cls)).add(f[1]);
  }
}
let fields = 0, records = 0;
for (const c of M.classes) for (const f of c[2]) {
  if (f[1] === null && f[2] === 0 && [c[0], ...c[1]].some((n) => setFields.get(n.split("<")[0])?.has(f[0]))) { f[2] = 3; fields++; }
}
for (const r of M.records) if (r.length < 4) {
  const t = M.consts.find((x) => typeof x == "string" && x[0] == "\x1f" && x.replace(/\?$/, "").replace(/<.*$/, "").endsWith("\x1e" + r[0]));
  r[3] = t ? t.slice(0, t.indexOf("\x1e")) : "\x1f?" + r[0];
  records++;
}
writeFileSync(outPath, JSON.stringify(M));
console.log(`stage 1: ${fields} fields start as an empty Set, ${records} records carry their key`);
