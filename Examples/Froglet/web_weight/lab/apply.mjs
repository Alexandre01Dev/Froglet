// node --expose-internals apply.mjs <runtime.mjs> <built folder or work folder of the check> <out folder> [<name>...]: the same pages with their module
// written in the other form (js.mjs), so that the check and the bench can run them (`check.mjs ... --run-only`).
//
// <runtime.mjs> is the page's runtime whole and without comments, as Site/design/page-compiler/runtime.mjs joins it.
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import path from "node:path";
import { read, size } from "./ir.mjs";
import { dead } from "./passes.mjs";
import { infer } from "./types.mjs";
import { flow } from "./flow.mjs";
import { pieces } from "./link.mjs";
import { emit } from "./js.mjs";
import { CASES } from "../check/cases.mjs";

const [runtime, from, to, ...only] = process.argv.slice(2), R = () => pieces(runtime);
const folders = readdirSync(from).some((f) => f.endsWith("froglet-vm.js")) ? [["", from]] : readdirSync(from).filter((d) => statSync(path.join(from, d)).isDirectory() && existsSync(path.join(from, d, "froglet-vm.js"))).map((d) => [d, path.join(from, d)]);
let bad = 0;
if (!only.length && folders[0][0]) { mkdirSync(to, { recursive: true }); for (const f of readdirSync(from)) if (f.endsWith(".log")) cpSync(path.join(from, f), path.join(to, f)); }
for (const [d, folder] of folders) {
    if (only.length && !only.includes(d)) continue;
    const out = path.join(to, d);
    rmSync(out, { recursive: true, force: true }); mkdirSync(path.dirname(out), { recursive: true }); cpSync(folder, out, { recursive: true });
    if (existsSync(`${folder}.log`)) cpSync(`${folder}.log`, `${out}.log`);
    const file = readdirSync(folder).find((f) => f.endsWith(".js") && !f.startsWith("froglet-") && readFileSync(path.join(folder, f), "utf8").includes("= run("));
    const steps = CASES.find((c) => c.name === d)?.steps, asked = [...(process.env.CALLS?.split(",") ?? []), ...(steps ? JSON.parse(readFileSync(steps, "utf8")).flatMap((s) => (s.call ? [s.call] : [])) : [])]; // what a page's own JavaScript calls by its name
    const before = size(readFileSync(path.join(folder, file), "utf8")), machine = size(readFileSync(path.join(folder, "froglet-vm.js"), "utf8"));
    try {
        const P = dead(read(path.join(folder, file))), exported = [...new Set(asked)].filter((n) => P.funcs.some((f) => f.name === n));
        if (process.env.APP) P.M.start = -1; // a page whose `start` is not what starts it (a style of that name): by its app
        if (process.env.TYPES) infer(P, { exported, trust: process.env.TYPES === "trust" }); else flow(P, { exported });
        const js = emit(P, R(), { exported, ...(process.env.TEXTS ? { texts: +process.env.TEXTS } : {}) });
        writeFileSync(path.join(out, file), js.text); rmSync(path.join(out, "froglet-vm.js"));
        const after = size(js.text);
        console.log(`${(d || path.basename(folder)).padEnd(28)} ${before.map((b, i) => b + machine[i]).join("/").padEnd(24)} -> ${after.join("/")}`);
        if (process.env.LONG) writeFileSync(path.join(out, "long.txt"), js.long);
    } catch (error) { bad++; console.log(`${d.padEnd(28)} ${String(error?.stack ?? error).split("\n").slice(0, 3).join(" | ")}`); }
}
process.exit(bad ? 1 : 0);
