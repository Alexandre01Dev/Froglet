// forms.mjs: do the two forms of a page do the same? Builds every example of the documentation that a page can hold, once with
// its module on the machine (froglet-vm.js) and once as JavaScript, runs both without a browser (page.mjs), and compares.
//
//   node check/forms.mjs <frog> <work folder> [<example or beginning of its name>...] [--examples=<folder> [--every]] [--limit=<seconds>] [--keep]
//
// <frog>         the native frog, or the folder of the command line as JavaScript (../frog.mjs).
// <work folder>  a copy of the examples, for a build may write beside what it reads; the pages; and results.jsonl, a line for
//                each program. The pages that do the same are removed once compared; --keep leaves them.
// --examples     where the examples are: Site/examples of this repository, unless said. A folder with an example.json is one;
//                its programs are main.flet, main.fletx, app.fletx, and the folder itself where a page of it names a program.
//                Of another folder (Examples, a folder of tests), every .flet and .fletx file is a program, with --every.
//
// Compared: whether it builds, the warnings and the errors of the build, every line the page prints in its order (errors with
// their codes and texts), how it stops; then what stays of it once every button is pressed, every field filled and the usual
// keys are typed, with the page as it is then; what the module gives, and what its functions answer to JavaScript that calls
// them with nothing, with values of their types, and with others. The clock, chance and the identifiers are the runner's.
// A page that never ends is stopped after the limit, and what it printed first is compared.
//
// It ends with the gaps by cause, and code 1 when there is one. Where the build says that a page keeps its machine, the module
// must be the same text as the other form's.
import { constants, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync, appendFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Worker } from "node:worker_threads";
import { openFrog } from "../frog.mjs";

const HERE = path.dirname(fileURLToPath(import.meta.url)), REPO = path.resolve(HERE, "../../../..");
const flags = new Map(process.argv.slice(2).filter((a) => a.startsWith("--")).map((a) => { const [name, value] = a.slice(2).split("="); return [name, value ?? true]; }));
const [frogPath, workPath, ...wanted] = process.argv.slice(2).filter((a) => !a.startsWith("--"));
if (!frogPath || !workPath) { console.error("usage: node forms.mjs <frog> <work folder> [<example>...] [--examples=<folder> [--every]] [--limit=<seconds>] [--keep]"); process.exit(2); }
const examples = path.resolve(flags.get("examples") ?? path.join(REPO, "Site/examples")), work = path.resolve(workPath), copy = path.join(work, "examples");
const STACK = 1 + 152 / 1024; // what a browser gives a page, 984 KB: Node keeps 192 of a thread's
const LIMIT = Number(flags.get("limit") ?? 10) * 1000, MOST = 4000;
const FORMS = { machine: ["--no-direct-js"], direct: [] };
if (!existsSync(examples)) { console.error(`no examples at ${examples}: --examples=<folder>`); process.exit(2); }

// ---- The programs
const found = [];
const look = (folder) => {
    const entries = readdirSync(path.join(examples, folder), { withFileTypes: true }).filter((e) => e.name !== "node_modules").sort((a, b) => (a.name < b.name ? -1 : 1)), names = entries.map((e) => e.name);
    if (names.includes("example.json")) {
        for (const name of ["main.flet", "main.fletx", "app.fletx"]) if (names.includes(name)) found.push({ folder, input: name });
        if (names.some((n) => n.endsWith(".html") && readFileSync(path.join(examples, folder, n), "utf8").includes("application/froglet"))) found.push({ folder, input: "" });
        return;
    }
    if (flags.has("every")) for (const name of names) if (/\.fletx?$/.test(name)) found.push({ folder, input: name });
    for (const e of entries) if (e.isDirectory()) look(path.join(folder, e.name));
};
look("");
const programs = found.filter((p) => wanted.length === 0 || wanted.some((w) => p.folder === w || p.folder.startsWith(w)));
if (programs.length === 0) { console.error("no example has such a name"); process.exit(2); }
mkdirSync(work, { recursive: true });
rmSync(copy, { recursive: true, force: true });
cpSync(examples, copy, { recursive: true, mode: constants.COPYFILE_FICLONE });
// The project files above an example are read with it.
const above = (folder) => { const out = []; for (let at = path.dirname(folder); ; at = path.dirname(at)) { for (const n of ["project.pad", "frog.lock"]) if (existsSync(path.join(copy, at, n))) out.push(path.join(copy, at, n)); if (at === "." || at === "") return out; } };

// ---- What is done to a page once it has started
const VALUES = { Int: 3, Float: 2.5, String: "frog", Bool: true };
function stepsFor(program) {
    const steps = [{ dump: true }, { each: "button" }, { dump: true }, { fill: "input", text: "3" }, { fill: "textarea", text: "a frog" }, { fill: "select", text: "1" }, { each: "form", with: "submit" }, { each: "a" }, { each: "canvas", with: "pointerdown", init: { clientX: 4, clientY: 5, button: 0 } }, { each: "canvas", with: "pointermove", init: { clientX: 8, clientY: 9 } }];
    for (const key of ["ArrowRight", "Enter", "a"]) for (const target of ["document", "window"]) steps.push({ event: "keydown", target, init: { key } });
    steps.push({ advance: 1000 }, { dump: true }, { exports: true });
    if (program.input.endsWith(".flet")) {
        const text = readFileSync(path.join(examples, program.folder, program.input), "utf8");
        for (const [, name, given] of text.matchAll(/^(?:export )?(?:async )?fun (\w+)\(([^)]*)\)/gm)) {
            const types = given.trim() === "" ? [] : given.split(",").map((p) => /:\s*(\w+)\??\s*(?:=.*)?$/.exec(p)?.[1]);
            steps.push({ call: name }, { call: name, with: types.map((t) => VALUES[t] ?? null) });
            if (types.length) steps.push({ call: name, with: types.map((t) => (t === "String" ? 1 : "other")) });
        }
    }
    return steps;
}

// ---- Running
const run = (folder, stepsPath, limit) => new Promise((resolve) => {
    const lines = [];
    let done = false;
    const thread = new Worker(path.join(HERE, "page.mjs"), { argv: [folder, "", stepsPath], workerData: { most: MOST }, stdout: true, stderr: true, resourceLimits: { stackSizeMb: STACK, maxOldGenerationSizeMb: 700 } });
    const end = (last) => { if (done) return; done = true; clearTimeout(timer); resolve({ lines: lines.map((l) => String(l).replaceAll(folder, "")), end: last }); };
    const timer = setTimeout(() => { thread.terminate(); end("never ended"); }, limit);
    thread.on("message", (line) => { if (!done && lines.length <= MOST) lines.push(line); });
    thread.stdout.resume(); thread.stderr.resume();
    thread.on("error", (error) => end(`broken: ${error?.code ?? error?.message ?? error}`));
    thread.on("exit", () => setImmediate(() => end("ended")));
});

const said = (text) => text.split("\n").filter((line) => /^(warning|error)\b/.test(line)).map((line) => line.replaceAll(copy, "").trim());
const scriptOf = (folder) => readdirSync(folder, { recursive: true }).filter((f) => f.endsWith(".js") && !path.basename(f).startsWith("froglet-")).sort().map((f) => readFileSync(path.join(folder, f), "utf8")).join("\n");
/** The first line that is not the same, or null. One that never ends may have had less time than the other. */
function apart(a, b) {
    const n = a.end === "never ended" || b.end === "never ended" ? Math.min(a.lines.length, b.lines.length) : Math.max(a.lines.length, b.lines.length);
    for (let i = 0; i < n; i++) if (a.lines[i] !== b.lines[i]) return { at: i + 1, machine: a.lines[i] ?? "(nothing)", direct: b.lines[i] ?? "(nothing)" };
    return a.end === b.end ? null : { at: n + 1, machine: `(${a.end})`, direct: `(${b.end})` };
}
/** A few words that gaps of one cause share. */
const cause = (gap) => {
    const short = (line) => /FLET\d{4}|LF\d{4}/.exec(line)?.[0] ?? (/^\(|^\[/.test(line) ? line.slice(0, 60) : /^! froglet: (.{0,60})/.exec(line)?.[1] ?? "a text");
    return gap.what === "build" && /^\(code/.test(gap.direct) ? `build: ${short(gap.machine)} is not said` : `${gap.what}: ${short(gap.machine)} -> ${short(gap.direct)}`;
};

// ---- All of them
const results = path.join(work, "results.jsonl");
writeFileSync(results, "");
const count = { built: 0, refused: 0, kept: 0, same: 0, endless: 0, lines: 0 }, gaps = [], reasons = new Map(), began = performance.now();
let frog = null, used = 0;
const build = async (program, form) => {
    if (used++ % 400 === 0) { await frog?.close(); frog = await openFrog(frogPath); } // its memory only grows
    const folder = path.join(work, "pages", program.folder, program.input || "site", form), cwd = path.join(copy, program.folder);
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(path.dirname(folder), { recursive: true });
    const { code, text } = await frog.run(["build", "--target", "web", program.input || ".", "-o", folder, ...FORMS[form]], { cwd, roots: [cwd, ...above(program.folder)] });
    return { folder, code, text, said: said(text) };
};
for (const [index, program] of programs.entries()) {
    const name = program.folder + (program.input === "main.flet" ? "" : `/${program.input || "(site)"}`), row = { name };
    const machine = await build(program, "machine"), direct = await build(program, "direct");
    let gap = null;
    if (machine.code !== direct.code || machine.said.join("\n") !== direct.said.join("\n")) {
        const at = machine.said.findIndex((l, i) => l !== direct.said[i]), i = at < 0 ? machine.said.length : at;
        const last = (b) => b.text.trim().split("\n").pop() ?? "";
        gap = { what: "build", at: i, machine: machine.said[i] ?? `(code ${machine.code}: ${last(machine)})`, direct: direct.said[i] ?? `(code ${direct.code}: ${last(direct)})` };
    } else if (machine.code !== 0) { count.refused++; row.refused = machine.said[0]?.slice(0, 200) ?? machine.text.trim().slice(-200); }
    else {
        count.built++;
        const why = [...direct.text.matchAll(/^(.*) keeps froglet-vm\.js: (.*)$/gm)].map((m) => m[2]);
        if (why.length) {
            count.kept++; row.kept = why;
            for (const w of why) reasons.set(w, [...(reasons.get(w) ?? []), name]);
        }
        if (why.length && scriptOf(machine.folder) === scriptOf(direct.folder)) count.same++;
        else {
            const stepsPath = path.join(work, "steps.json");
            writeFileSync(stepsPath, JSON.stringify(stepsFor(program)));
            let a = await run(machine.folder, stepsPath, LIMIT), b = await run(direct.folder, stepsPath, LIMIT);
            if ((a.end === "never ended") !== (b.end === "never ended")) [a, b] = [await run(machine.folder, stepsPath, LIMIT * 10), await run(direct.folder, stepsPath, LIMIT * 10)];
            const differs = apart(a, b);
            count.lines += a.lines.length;
            row.lines = a.lines.length; row.end = a.end;
            if (a.end === "never ended") count.endless++;
            if (differs) gap = { what: a.lines.slice(0, differs.at).some((l) => l === "dump:") ? "after" : "run", ...differs }; else count.same++;
        }
    }
    if (gap) { row.gap = gap; row.cause = cause(gap); gaps.push(row); console.log(`GAP ${name}  ${row.cause}\n    line ${gap.at}\n    machine  ${String(gap.machine).slice(0, 300)}\n    direct   ${String(gap.direct).slice(0, 300)}`); }
    appendFileSync(results, JSON.stringify(row) + "\n");
    if (!flags.has("keep") && !gap) rmSync(path.dirname(machine.folder), { recursive: true, force: true });
    if ((index + 1) % 100 === 0) console.log(`${index + 1} of ${programs.length} (${((performance.now() - began) / 1000).toFixed(0)} s): ${count.built} built, ${gaps.length} gaps, ${count.kept} keep the machine`);
}
await frog?.close();
if (!flags.has("keep")) rmSync(copy, { recursive: true, force: true });

// ---- What it says
const of = (list) => `${list.slice(0, 6).join(" ")}${list.length > 6 ? ` and ${list.length - 6} more` : ""}`;
console.log(`\n${programs.length} programs: ${count.built} make a page, ${count.refused} are refused by both builds with the same words. ${count.same} pages do the same in both forms (${count.lines} lines; ${count.endless} never end, and were stopped).`);
if (reasons.size) { console.log(`${count.kept} keep froglet-vm.js:`); for (const [why, who] of [...reasons].sort((a, b) => b[1].length - a[1].length)) console.log(`  ${who.length}  ${why}: ${of(who)}`); }
const byCause = Map.groupBy(gaps, (g) => g.cause);
if (gaps.length) { console.log(`${gaps.length} gaps:`); for (const [why, who] of [...byCause].sort((a, b) => b[1].length - a[1].length)) console.log(`  ${who.length}  ${why}: ${of(who.map((w) => w.name))}`); }
process.exit(gaps.length ? 1 : 0);
