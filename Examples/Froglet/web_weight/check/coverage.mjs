// coverage.mjs <frog> <work folder>: what the check's programs run of the page's machine, and what none of them reaches.
//
// Every program is built whole (`--keep-all`: the machine is then the same text in every page), run, and the engine's own
// coverage of the machine is joined. Prints the operations, the members, the functions of the libraries and the other
// functions that no program reached. For whoever adds a program, or changes the machine.
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { CASES } from "./cases.mjs";

const HERE = path.dirname(fileURLToPath(import.meta.url)), [frog, workPath, ...flags] = process.argv.slice(2), work = path.resolve(workPath);
if (!flags.includes("--run-only")) execFileSync(process.execPath, [path.join(HERE, "check.mjs"), frog, work, "--keep-all", "--build-only"], { stdio: "inherit" });
mkdirSync(path.join(work, "coverage"), { recursive: true });

let text = null, reached = null;
const functions = new Map(); // "start-end" -> {name, count}
for (const c of CASES) {
    const machine = path.join(work, c.name, "froglet-vm.js"), file = path.join(work, "coverage", `${c.name}.json`);
    if (c.refused) continue;
    if (!existsSync(machine)) { console.log(`${c.name}: not built`); continue; }
    const own = readFileSync(machine, "utf8");
    if (text === null) { text = own; reached = new Uint8Array(own.length); }
    if (own !== text) { console.log(`${c.name}: its machine is another text, left out`); continue; }
    execFileSync(process.execPath, ["--stack-size=900", path.join(HERE, "page.mjs"), path.join(work, c.name), "", c.steps ?? ""], { env: { ...process.env, PAGE_COVERAGE: file }, stdio: ["ignore", "ignore", "inherit"] });
    // Inner ranges come after the outer ones they correct.
    const mine = new Int32Array(own.length).fill(-1);
    for (const f of JSON.parse(readFileSync(file, "utf8")).sort((a, b) => a.ranges[0].startOffset - b.ranges[0].startOffset || b.ranges[0].endOffset - a.ranges[0].endOffset)) {
        for (const r of f.ranges) mine.fill(r.count, r.startOffset, r.endOffset);
        const { startOffset: s, endOffset: e, count } = f.ranges[0], key = `${s}-${e}`, known = functions.get(key);
        functions.set(key, { name: f.functionName, start: s, end: e, count: (known?.count ?? 0) + count });
    }
    for (let i = 0; i < mine.length; i++) if (mine[i] > 0) reached[i] = 1;
}

const ops = JSON.parse(/^const OPS=(\[.*?\]);?$/ms.exec(text)?.[1] ?? "null") ?? /const OPS="([^"]+)"/.exec(text)?.[1].split(/[ ,]/) ?? [];
const labels = (from, to, form) => [...text.slice(from, to).matchAll(form)].map((m) => ({ name: m[1], at: from + m.index + m[0].length }));
const interpreter = text.indexOf("switch(o){"), members = text.indexOf("const $mem=");
const unreached = (list) => list.filter((l) => !reached[l.at]).map((l) => l.name);
const say = (title, all, missing) => console.log(`\n${title}: ${all - missing.length} of ${all} reached${missing.length ? `; not: ${missing.join(" ")}` : ""}`);
const cases = labels(interpreter, text.length, /\bcase (\d+):/g), names = labels(members, text.indexOf("\nconst ", members + 10), /case"([^"]+)":/g);
say("Operations", cases.length, unreached(cases).map((n) => ops[n] ?? n));
say("Members", names.length, unreached(names));
const all = [...functions.values()].filter((f) => f.start > 0 || f.end < text.length), libraries = all.filter((f) => /^(std|native|froglet)[\w.]*\./.test(f.name));
say("Functions of the libraries", libraries.length, libraries.filter((f) => !f.count).map((f) => f.name));
const others = all.filter((f) => !libraries.includes(f) && f.name);
say("Other named functions", others.length, others.filter((f) => !f.count).map((f) => `${f.name}@${f.start}`));
const bytes = reached.reduce((n, r) => n + r, 0);
console.log(`\n${bytes} of ${text.length} characters of the machine reached (${(100 * bytes / text.length).toFixed(1)} %)`);
const gaps = [];
for (let i = 0; i < text.length; i++) if (!reached[i]) { let j = i; while (j < text.length && !reached[j]) j++; gaps.push([i, j]); i = j; }
if (flags.includes("--gaps")) for (const [a, b] of gaps.filter(([a, b]) => b - a > 25)) console.log(`${a}-${b}: ${text.slice(a, b).replace(/\s+/g, " ").slice(0, 170)}`);
