// node --expose-internals apply.mjs <runtime.mjs> <built folder or work folder of the check> <out folder> [<name>...]: the same pages with their module
// written in the other form (js.mjs), so that the check and the bench can run them (`check.mjs ... --run-only`).
//
// By the environment:
//   CALLS=a,b      the functions a host, or the page's own JavaScript, calls by name, in place of every named function of the program;
//                  "exports": only those the program exports; "values": all the named functions the
//                  program takes as values; "all": any function, as the bytecode allows
//   APP=1          the page starts by its App, not by a function called start (a style or a component may have that name)
//   TYPES=local    types found in each function alone instead of values followed; "trust": the types as declared
//   TEXTS=n        a text of n characters or more that comes back gets a name (20)
//   OFF=a,b        steps left out: tree, loops, inline, literals
//   TIME=1         the processor's time of the analysis and of the writing
//   LONG=1         the same text before its names are shortened, in long.txt; RAW=<file> the text before its last pass
//
// <runtime.mjs> is the page's runtime whole and without comments, as Site/design/page-compiler/runtime.mjs joins it.
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import path from "node:path";
import { read, size } from "./ir.mjs";
import { copies, dead } from "./passes.mjs";
import { infer } from "./types.mjs";
import { flow } from "./flow.mjs";
import { effects } from "./effects.mjs";
import { templatesOf } from "./templates.mjs";
import { pieces } from "./link.mjs";
import { emit } from "./js.mjs";
import { CASES } from "../check/cases.mjs";

const OFF = new Set((process.env.OFF ?? "").split(","));
const [runtime, from, to, ...only] = process.argv.slice(2), R = () => pieces(runtime);
const folders = readdirSync(from).some((f) => f.endsWith("froglet-vm.js")) ? [["", from]] : readdirSync(from).filter((d) => statSync(path.join(from, d)).isDirectory() && existsSync(path.join(from, d, "froglet-vm.js"))).map((d) => [d, path.join(from, d)]);
// The functions of std.ui, and those the compiler makes: no page calls them by name.
const LIBRARY = /^(fx_\w*|sg_\w*|__\w*|className|addStyle|removeStyle|flush)$/;
let bad = 0;
if (!only.length && folders[0][0]) { mkdirSync(to, { recursive: true }); for (const f of readdirSync(from)) if (f.endsWith(".log")) cpSync(path.join(from, f), path.join(to, f)); }
for (const [d, folder] of folders) {
    if (only.length && !only.includes(d)) continue;
    const out = path.join(to, d);
    rmSync(out, { recursive: true, force: true }); mkdirSync(path.dirname(out), { recursive: true }); cpSync(folder, out, { recursive: true });
    if (existsSync(`${folder}.log`)) cpSync(`${folder}.log`, `${out}.log`);
    const file = readdirSync(folder).find((f) => f.endsWith(".js") && !f.startsWith("froglet-") && readFileSync(path.join(folder, f), "utf8").includes("= run("));
    const steps = CASES.find((c) => c.name === d)?.steps, asked = !process.env.CALLS ? [] : [...process.env.CALLS.split(","), ...(steps ? JSON.parse(readFileSync(steps, "utf8")).flatMap((s) => (s.call ? [s.call] : [])) : [])]; // what a page's own JavaScript calls by its name
    const before = size(readFileSync(path.join(folder, file), "utf8")), machine = size(readFileSync(path.join(folder, "froglet-vm.js"), "utf8"));
    try {
        const cpu = [process.cpuUsage()], step = () => cpu.push(process.cpuUsage()), took = (i) => ((cpu[i].user + cpu[i].system - cpu[i - 1].user - cpu[i - 1].system) / 1e6).toFixed(1);
        const P = copies(dead(read(path.join(folder, file))));
        // CALLS=values: every named function that the program takes as a value (`[handle, ask]`), without a list written by hand.
        if (process.env.CALLS === "values") for (const f of [P.top, ...P.funcs]) for (const c of f.code) if (c.o === "MakeClosure" && /^[A-Za-z_]\w*$/.test(P.funcs[c.a].name) && !P.funcs[c.a].caps.length) asked.push(P.funcs[c.a].name);
        if (process.env.CALLS === "all") for (const f of P.funcs) if (/^[A-Za-z_]\w*$/.test(f.name) && !f.caps.length) asked.push(f.name); // as the bytecode allows
        P.exports = [...P.tail.matchAll(/const fn(\d+)=\(\.\.\.a\)=>call\(("(?:[^"\\]|\\.)*"),\.\.\.a\)(\?\.f\?\?null)?;/g)].map((m) => [JSON.parse(m[2]), !!m[3]]);
        for (const [n] of P.exports) asked.push(n);
        if (P.M.app >= 0) asked.push("App");
        // Any named function of the program that the module holds answers call(name), exported or not. CALLS=exports: only those it exports.
        if (!process.env.CALLS) for (const f of P.funcs) if (/^[A-Za-z_]\w*$/.test(f.name) && !f.caps.length && !LIBRARY.test(f.name)) asked.push(f.name);
        const exported = [...new Set(asked)].filter((n) => P.funcs.some((f) => f.name === n));
        if (process.env.APP) P.M.start = -1; // a page whose `start` is not what starts it (a style of that name): by its app
        if (process.env.TYPES) infer(P, { exported, trust: process.env.TYPES === "trust" }); else { flow(P, { exported, templates: OFF.has("own") ? new Map() : templatesOf(readdirSync(folder).filter((f) => f.endsWith(".html")).map((f) => readFileSync(path.join(folder, f), "utf8")).join("")) }); if (!OFF.has("effects")) effects(P); }
        step();
        const js = emit(P, R(), { exported, ...(process.env.TEXTS ? { texts: +process.env.TEXTS } : {}) });
        step();
        writeFileSync(path.join(out, file), js.text);
        // Keep the runtime address for any other entry points. Drop the generated hint only
        // from the head of pages whose only external module is the converted one.
        for (const html of readdirSync(out).filter((name) => name.endsWith(".html"))) {
            const page = path.join(out, html), text = readFileSync(page, "utf8");
            const head = text.indexOf("</head>"), hint = '<link rel="modulepreload" href="froglet-vm.js">';
            if (head < 0 || !text.slice(0, head).includes(hint)) continue;
            const modules = text.match(/<script\b[^>]*>/gi) ?? [];
            if (modules.length !== 1 || modules[0] !== `<script type="module" src="${file}">`) continue;
            writeFileSync(page, text.slice(0, head).replace(hint, "") + text.slice(head));
        }
        const after = size(js.text);
        console.log(`${(d || path.basename(folder)).padEnd(28)} ${before.map((b, i) => b + machine[i]).join("/").padEnd(24)} -> ${after.join("/")}${/^(values|all)$/.test(process.env.CALLS) ? `   ${exported.length} functions by name` : ""}${process.env.TIME ? `   types ${took(1)} s, writing ${took(2)} s of processor` : ""}`);
        if (process.env.LONG) writeFileSync(path.join(out, "long.txt"), js.long);
    } catch (error) { bad++; console.log(`${d.padEnd(28)} ${String(error?.stack ?? error).split("\n").slice(0, 3).join(" | ")}`); }
}
process.exit(bad ? 1 : 0);
