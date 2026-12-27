// check.mjs: is anything lost? Builds the programs of the check with a frog, runs each page without a browser (page.mjs) and
// compares what it does with what is kept in expected/.
//
//   node check.mjs <frog> <work folder> [<name>...] [--keep-all | --no-direct-js] [--build-only | --run-only]
//   node check.mjs <frog> <work folder> [<name>...] --write[=<suffix>]
//
// <frog>         the native frog, or the folder of the command line as JavaScript (../frog.mjs).
// <work folder>  where the pages go: <work>/<name>/ and what the frog said, <work>/<name>.log. Nothing else is written.
// <name>         only these programs.
// --keep-all     the pages built without any cut (`frog build --keep-all`): they must do the same.
// --no-direct-js each page's module as bytecode, with the machine cut to what it uses: the same again. Without it, the module
//                is JavaScript alone, and the check says which pages keep froglet-vm.js. (--direct-js is the same as nothing.)
// --write        keeps what the pages do as the expected result, expected/<name>.txt (--write=x: expected/<name>.x.txt).
//
// A program is what cases.mjs lists. Each line it prints must be the line of expected/<name>.txt, or that of another file
// expected/<name>.<suffix>.txt: the accepted answers where two frogs do not say the same (README.md says which they are).
// The end is an exit code: 0 when every program does what is expected.
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Worker } from "node:worker_threads";
import { openFrog } from "../frog.mjs";
import { CASES, layOut } from "./cases.mjs";

const HERE = path.dirname(fileURLToPath(import.meta.url)), EXPECTED = path.join(HERE, "expected");
const flags = process.argv.slice(2).filter((a) => a.startsWith("--")), [frogPath, workPath, ...names] = process.argv.slice(2).filter((a) => !a.startsWith("--"));
if (!frogPath || !workPath) { console.error("usage: node check.mjs <frog> <work folder> [<name>...] [--keep-all | --no-direct-js] [--build-only | --run-only] [--write[=<suffix>]]"); process.exit(2); }
const write = flags.find((f) => f.startsWith("--write")), suffix = write?.split("=")[1];
const work = path.resolve(workPath), sources = path.join(work, "src");
const cases = CASES.filter((c) => names.length === 0 || names.includes(c.name));
for (const name of names) if (!CASES.some((c) => c.name === name)) { console.error(`no program is named ${name}: ${CASES.map((c) => c.name).join(" ")}`); process.exit(2); }
const began = performance.now(), seconds = () => ((performance.now() - began) / 1000).toFixed(1);

// ---- Building. What the frog says is part of what is checked: its warnings, and its errors where a program is refused.
const said = (text) => text.split("\n").filter((line) => /^(warning|error)\b/.test(line)).map((line) => `frog: ${line.replaceAll(sources, "").trim()}`);
const built = new Map();
if (!flags.includes("--run-only")) {
    mkdirSync(work, { recursive: true });
    for (const c of cases) layOut(c, path.join(sources, c.name));
    const frog = await openFrog(frogPath);
    const one = async (c) => {
        const folder = path.join(work, c.name);
        rmSync(folder, { recursive: true, force: true });
        const input = path.join(sources, c.name, c.input ?? "");
        const { code, text } = await frog.run(["build", "--target", "web", input, "-o", folder, ...flags.filter((f) => ["--keep-all", "--direct-js", "--no-direct-js"].includes(f))], { cwd: path.join(sources, c.name) });
        writeFileSync(path.join(work, `${c.name}.log`), text);
        built.set(c.name, { code, said: said(text) });
    };
    for (const c of cases) await one(c);
    await frog.close();
}
const buildSeconds = seconds();
if (!["--keep-all", "--no-direct-js", "--run-only"].some((f) => flags.includes(f))) { const kept = cases.filter((c) => existsSync(path.join(work, c.name, "froglet-vm.js"))); console.log(kept.length ? `pages that keep froglet-vm.js: ${kept.map((c) => c.name).join(" ")}` : "no page keeps froglet-vm.js"); }
if (flags.includes("--build-only")) {
    const wrong = cases.filter((c) => (built.get(c.name).code !== 0) !== Boolean(c.refused));
    for (const c of wrong) console.log(`${c.name}: ${built.get(c.name).said.join(" / ") || "built, and it should be refused"}`);
    console.log(`${built.size} programs built in ${buildSeconds} s`);
    process.exit(wrong.length ? 1 : 0);
}

// ---- Running: a thread for each page, so that none sees what another left, and one that never ends is stopped.
const LIMIT = 30_000;
const run = (c) => new Promise((resolve) => {
    const thread = new Worker(path.join(HERE, "page.mjs"), { argv: [path.join(work, c.name), "", c.steps ?? ""], stdout: true, stderr: true, resourceLimits: { stackSizeMb: 1 } });
    let text = "", done = false;
    const end = (last) => { if (done) return; done = true; clearTimeout(timer); resolve(text + last); };
    const timer = setTimeout(() => { thread.terminate(); end("[it never ended]\n"); }, LIMIT);
    for (const pipe of [thread.stdout, thread.stderr]) pipe.setEncoding("utf8").on("data", (t) => { text += t; });
    thread.on("error", (error) => end(`[broken] ${error?.message ?? error}\n`));
    thread.on("exit", () => setImmediate(() => end("")));
});
const results = new Map();
{
    const queue = [...cases];
    await Promise.all(Array.from({ length: Math.min(4, os.cpus().length) }, async () => {
        while (queue.length) {
            const c = queue.shift(), b = built.get(c.name);
            const log = path.join(work, `${c.name}.log`);
            if (b ? b.code !== 0 : !existsSync(path.join(work, c.name))) { results.set(c.name, [...(b?.said ?? said(existsSync(log) ? readFileSync(log, "utf8") : "")), "[not built]"]); continue; }
            const lines = (await run(c)).replaceAll(work, "").trimEnd().split("\n");
            results.set(c.name, [...(b?.said ?? (existsSync(log) ? said(readFileSync(log, "utf8")) : [])), ...lines]);
        }
    }));
}

// ---- Comparing
const answers = (name) => (existsSync(EXPECTED) ? readdirSync(EXPECTED) : []).filter((f) => f === `${name}.txt` || (f.startsWith(`${name}.`) && f.endsWith(".txt"))).sort((a, b) => a.length - b.length)
    .map((f) => ({ of: f.slice(name.length + 1, -4), lines: readFileSync(path.join(EXPECTED, f), "utf8").trimEnd().split("\n") }));
let bad = 0, lines = 0;
const others = new Map(); // the suffix of another accepted answer -> the programs that gave it
for (const c of cases) {
    const got = results.get(c.name), known = answers(c.name);
    lines += got.length;
    if (write !== undefined) {
        mkdirSync(EXPECTED, { recursive: true });
        const file = path.join(EXPECTED, suffix ? `${c.name}.${suffix}.txt` : `${c.name}.txt`), text = got.join("\n") + "\n";
        if (suffix && known.find((k) => k.of === "")?.lines.join("\n") + "\n" === text) { rmSync(file, { force: true }); continue; }
        if (!existsSync(file) || readFileSync(file, "utf8") !== text) { writeFileSync(file, text); console.log(`wrote ${path.relative(process.cwd(), file)}`); }
        continue;
    }
    if (known.length === 0) { bad++; console.log(`FAIL ${c.name}: nothing is expected of it yet (--write)`); continue; }
    const same = known.filter((k) => k.lines.length === got.length), differs = [];
    if (same.length === 0) {
        const at = got.findIndex((line, i) => !known.some((k) => k.lines[i] === line));
        differs.push([at < 0 ? got.length : at]);
    } else for (let i = 0; i < got.length; i++) {
        const from = same.find((k) => k.lines[i] === got[i]);
        if (!from) differs.push([i]);
        else if (from.of) others.set(from.of, (others.get(from.of) ?? new Set()).add(c.name));
    }
    if (differs.length === 0) continue;
    bad++;
    console.log(`FAIL ${c.name}: ${same.length ? `${differs.length} of ${got.length} lines` : `${got.length} lines, not ${known.map((k) => k.lines.length).join(" or ")}`}`);
    for (const [i] of differs.slice(0, 5)) console.log(`  line ${i + 1}\n    expected ${[...new Set(known.map((k) => k.lines[i] ?? "(nothing)"))].join("\n          or ")}\n    printed  ${got[i] ?? "(nothing)"}`);
    if (differs.length > 5) console.log(`  and ${differs.length - 5} more`);
}
for (const [of, which] of others) console.log(`answers of "${of}" accepted in: ${[...which].join(" ")}`);
if (write === undefined) console.log(`${cases.length - bad} of ${cases.length} programs do what is expected (${lines} lines; built in ${buildSeconds} s, ${seconds()} s in all, load ${os.loadavg()[0].toFixed(0)})`);
process.exit(bad ? 1 : 0);
