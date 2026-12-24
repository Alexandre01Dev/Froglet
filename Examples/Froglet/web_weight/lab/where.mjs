// where.mjs <built folder> [--kinds] [--classes]: where the bytes of a built module go.
//
// Two ways to count. "Alone": the text of that part, compressed by itself. "Without": what the whole module loses when the part
// is taken out and the rest is written again, which is what an idea that removes it can gain at most. The second is the one to
// rank by: compression shares a lot between the parts.
//
// Functions are put in groups by their name, the only trace of their file that a module keeps: std.ui's are fx_... and sg_...,
// the decoders the compiler writes for @json are __jd..., a style is a function that only gives its class names.
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { build, read, size, write } from "./ir.mjs";

const [folder, ...options] = process.argv.slice(2);
const file = readdirSync(folder).find((f) => f.endsWith(".js") && !f.startsWith("froglet-") && readFileSync(path.join(folder, f), "utf8").includes("= run("));
const P = read(path.join(folder, file)), { M } = P, whole = size(readFileSync(path.join(folder, file), "utf8")), K = M.consts;
const line = (name, n, alone, without) => console.log(`| ${name} | ${n} | ${alone ? alone.join("/") : ""} | ${without ? without.map((x, i) => whole[i] - x).join("/") : ""} | ${without ? `${(100 * (whole[1] - without[1]) / whole[1]).toFixed(1)} %` : ""} |`);
console.log(`${path.basename(folder)}/${file}: ${whole.join("/")}, ${P.funcs.length} functions, ${P.funcs.reduce((a, f) => a + f.code.length, P.top.code.length)} instructions, ${K.length} constants\n`);
console.log("| Part | How many | Alone | Without it, the module loses | of its gzip |\n|---|---|---|---|---|");

// ---- The parts of the format
const B = build(P), rebuilt = size(write(P, B)), text = (x) => size(JSON.stringify(x));
const without = (change) => { const C = { ...B }; change(C); return size(write(P, C)).map((x, i) => x + whole[i] - rebuilt[i]); };
line("instructions (code)", B.code.length / 3, text(B.code), without((C) => { C.code = []; }));
line("constants", B.consts.length, text(B.consts), without((C) => { C.consts = []; }));
line("table of functions", B.funcs.length, text(B.funcs), without((C) => { C.funcs = []; }));
line("of which their names", B.funcs.length, text(B.funcs.map((f) => f[0])), without((C) => { C.funcs = B.funcs.map((f) => ["", ...f.slice(1)]); }));
line("classes, records, enums", B.classes.length + B.records.length + B.enums.length, text([B.classes, B.records, B.enums]), without((C) => { C.classes = []; C.records = []; C.enums = []; }));
line("table of types", (B.types ?? []).length, text(B.types ?? []), without((C) => { C.types = []; }));

// ---- The constants, by what they are and how often the code names them
const uses = new Map(), typeUse = new Set(), nameUse = new Set();
const NAMES = new Set(["CallObjectMethod", "CallNativeMethod", "GetNativeProperty", "CreateNativePropertyReference"]), TYPES = new Set(["CheckType", "TypeIs", "CastType"]);
for (const f of [P.top, ...P.funcs]) for (const x of f.code) { const k = x.o === "EnterTry" ? x.b : x.o === "LoadConstant" || NAMES.has(x.o) || TYPES.has(x.o) ? x.a : -1; if (k < 0) continue; uses.set(k, (uses.get(k) ?? 0) + 1); if (TYPES.has(x.o) || x.o === "EnterTry") typeUse.add(k); if (NAMES.has(x.o)) nameUse.add(k); }
const kindOf = (v, k) => (typeof v !== "string" ? "numbers and others" : typeUse.has(k) ? "names of types (checks)" : nameUse.has(k) ? "names of members" : /^(lf|fx)-[0-9a-f]{12}$/.test(v) ? "names of styles and templates (lf-, fx-)" : /<\w+[\s>]/.test(v) ? "texts: HTML" : /^[MLHVCSQTAZmlhvcsqtaz\d\s.,-]{12,}$/.test(v) ? "texts: drawings (paths)" : /\s/.test(v) || v.length > 24 || /[^\x00-\x7f]/.test(v) ? "texts: sentences" : "texts: short words");
const kinds = new Map();
K.forEach((v, k) => { if (!uses.has(k)) return; const n = kindOf(v, k); (kinds.get(n) ?? kinds.set(n, []).get(n)).push(k); });
for (const [n, list] of [...kinds].sort((a, b) => JSON.stringify(b[1].map((k) => K[k])).length - JSON.stringify(a[1].map((k) => K[k])).length)) { const gone = new Set(list.map((k) => K[k])); line(`constants, ${n}`, list.length, text(list.map((k) => K[k])), without((C) => { C.consts = B.consts.map((v) => (gone.has(v) ? 0 : v)); })); }
const once = [...uses].filter(([, n]) => n === 1).length, many = [...uses].filter(([, n]) => n > 1);
console.log(`\nConstants named once: ${once}; more than once: ${many.length}, ${many.reduce((a, [, n]) => a + n, 0)} times in all.`);

// ---- The functions, by group
const group = (f) => (/^fx_|^sg_|^(className|flush)$/.test(f.name) ? "std.ui" : /^__jd|^decode[A-Z]\w*$/.test(f.name) ? "JSON decoders the compiler writes (@json)" : f.name.startsWith("$lambda") ? "lambdas" : f.code.length === 5 && f.code[0].o === "LoadConstant" ? "a function that gives one constant" : f.code.length <= 14 && f.code[0].o === "LoadGlobal" && f.params === 1 ? "setters of a signal" : f.code.length <= 8 && f.params === 0 && f.code.some((x) => x.o === "LoadGlobal") ? "getters of a signal" : options.includes("--classes") && f.name.includes(".") ? f.name.split(".")[0] : "the rest");
const groups = new Map(); P.funcs.forEach((f, i) => { const g = group(f); (groups.get(g) ?? groups.set(g, []).get(g)).push(i); });
console.log("\n| Functions | How many | Instructions | Without them, the module loses | of its gzip |\n|---|---|---|---|---|");
const shown = [...groups].map(([g, list]) => [g, list, list.reduce((a, i) => a + P.funcs[i].code.length, 0)]).sort((a, b) => b[2] - a[2]).slice(0, options.includes("--classes") ? 24 : 12);
for (const [g, list, n] of shown) { const out = new Set(list), Q = { ...P, funcs: P.funcs.map((f, i) => (out.has(i) ? { ...f, name: "", code: [], cells: [], caps: [], pt: [], more: [] } : f)) }, w = size(write(Q, build(Q))).map((x, i) => x + whole[i] - rebuilt[i]); console.log(`| ${g} | ${list.length} | ${n} | ${w.map((x, i) => whole[i] - x).join("/")} | ${(100 * (whole[1] - w[1]) / whole[1]).toFixed(1)} % |`); }
