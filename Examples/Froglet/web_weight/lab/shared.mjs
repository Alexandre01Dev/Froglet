// shared.mjs <built folder>=<long.txt of the same page>...: what a site gains when its pages take std.ui and the runtime from one
// file they share. For each page: the whole module, what is std.ui or runtime, and what is the page's own. The shared file holds
// what any of the pages uses. (long.txt is what apply.mjs writes with LONG=1; node --expose-internals.)
import { readFileSync, readdirSync } from "node:fs";
import path from "node:path";
import { parse } from "./ast.mjs";
import { read, size } from "./ir.mjs";
import { dead } from "./passes.mjs";

const UI = /^fx_|^sg_|^(className|flush)$/, pages = [], shared = new Map();
for (const word of process.argv.slice(2)) {
    const [, folder, long] = /^(.+)=(.+)$/.exec(word), text = readFileSync(long, "utf8"), file = readdirSync(folder).find((f) => f.endsWith(".js") && !f.startsWith("froglet-")), P = dead(read(path.join(folder, file))), pieces = [];
    for (const s of parse(text).body) if (s.type === "VariableDeclaration") for (const d of s.declarations) pieces.push([d.id.name, text.slice(d.start, d.end)]); else pieces.push([s.type === "ClassDeclaration" ? s.id.name : null, text.slice(s.start, s.end)]);
    const common = ([n]) => n && (!n.startsWith("$$") || UI.test(P.funcs[+/^\$\$f(\d+)$/.exec(n)?.[1]]?.name ?? "")), title = (n) => { const f = /^\$\$f(\d+)$/.exec(n); return f ? P.funcs[+f[1]].name : n; };
    // A function of std.ui has another number in each page: by its own name here.
    const as = new Map(pieces.filter(common).map(([n]) => [n, title(n)])), said = (t) => t.replace(/\$\$f\d+/g, (n) => as.get(n) ?? n);
    for (const p of pieces.filter(common)) if (!shared.has(title(p[0])) || shared.get(title(p[0])).length < p[1].length) shared.set(title(p[0]), said(p[1]));
    pages.push([path.basename(folder), pieces.map((p) => said(p[1])), pieces.filter((p) => !common(p)).map((p) => said(p[1]))]);
}
// The names the modules declare get short ones, the same everywhere.
const all = [...pages.flatMap((p) => p[1]), ...shared.values()].join(";"), declared = [...new Set([...all.matchAll(/(?:^|[;,])((?:\$\$?|[A-Z_])[\w$]*|fx_\w+|sg_\w+|className|flush)(?==)/g)].map((m) => m[1]))].filter((n) => n.length > 2), uses = new Map();
for (const m of all.matchAll(/[\w$]+/g)) uses.set(m[0], (uses.get(m[0]) ?? 0) + 1);
const A = "ABCDEFGHIJKLMNOPQRSTUVWXYZ", B = A + A.toLowerCase(), short = new Map(declared.sort((a, b) => uses.get(b) - uses.get(a)).map((n, i) => [n, i < 26 ? A[i] : i < 26 + 26 * 52 ? A[Math.floor((i - 26) / 52)] + B[(i - 26) % 52] : `${A[i % 26]}${i}`]));
const named = (list) => list.join(";").replace(/[\w$]+/g, (n) => short.get(n) ?? n);
const common = size(named([...shared.values()]));
console.log("| Page | Its module, whole | Its own part | std.ui and runtime of all these pages |\n|---|---|---|---|");
for (const [name, whole, own] of pages) console.log(`| ${name} | ${size(named(whole)).join("/")} | ${size(named(own)).join("/")} | ${common.join("/")} |`);
