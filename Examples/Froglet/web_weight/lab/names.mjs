// names.mjs <built folder> <out folder>: the same page with short names for its styles, templates and holes (lf-<12 letters> and
// fx-<12 letters> as frog writes them, data-fx="3" as data-fx=3 stays): a, b, c... the most used first, the same in the module,
// the sheets and the page. Says what each file weighs before and after.
import { cpSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { size } from "./ir.mjs";

const [from, to] = process.argv.slice(2), files = readdirSync(from).filter((f) => /\.(js|css|html)$/.test(f) && f !== "froglet-vm.js");
rmSync(to, { recursive: true, force: true }); mkdirSync(path.dirname(to), { recursive: true }); cpSync(from, to, { recursive: true });
const texts = new Map(files.map((f) => [f, readFileSync(path.join(from, f), "utf8")])), NAME = /\b(lf|fx)-[0-9a-f]{12}\b/g, n = new Map();
for (const t of texts.values()) for (const m of t.matchAll(NAME)) n.set(m[0], (n.get(m[0]) ?? 0) + 1);
const A = "abcdefghijklmnopqrstuvwxyz", B = A + "0123456789", list = [];
for (const a of A) list.push(a); for (const a of A) for (const b of B) list.push(a + b); for (const a of A) for (const b of B) for (const c of B) list.push(a + b + c);
// Not a name that the page has already.
const taken = new Set([...texts.values()].flatMap((t) => [...t.matchAll(/(?:class|id)="?([\w -]+)|\.([a-z][\w-]*)\s*[,{:>.]|#([a-z][\w-]*)/g)].flatMap((m) => (m[1] ?? m[2] ?? m[3]).split(" "))));
const short = list.filter((x) => !taken.has(x)), as = new Map([...n].sort((a, b) => b[1] - a[1]).map(([k], i) => [k, short[i]]));
let was = [0, 0, 0], is = [0, 0, 0];
for (const [f, t] of texts) { const u = t.replace(NAME, (m) => as.get(m)); writeFileSync(path.join(to, f), u); const a = size(t), b = size(u); was = was.map((x, i) => x + a[i]); is = is.map((x, i) => x + b[i]); console.log(`${f.padEnd(24)} ${a.join("/").padEnd(24)} -> ${b.join("/")}`); }
console.log(`${"all".padEnd(24)} ${was.join("/").padEnd(24)} -> ${is.join("/")}   ${as.size} names`);
