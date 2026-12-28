// speed.mjs: how fast the pages of a frog start and run, by turns with those of another frog, without a browser.
//
//   node speed.mjs <label>=<frog or built folder>... --work <folder> [--rounds 7] [--only a,b] [--page <name>=<folder in each>]...
//
//   <label>=<frog>      a native frog, or the folder of the command line as JavaScript (frog.mjs): the programs of speed/ are
//                       built with it into <work>/<label>/<program>/
//   <label>=<folder>    pages that are already built: one folder for each program, named as below. A script that rewrites
//                       pages is measured like this, before anything is written in Froglet
//   --page <name>=<f>   only the start of one more page, <f> being its folder: a path, with {label} where the labels differ
//
// The programs: hello and counter for the start; numbers, texts and records, three turns of a loop each; rows, a list of 200
// rows that is filled, clicked, turned over and emptied. Each measure is a process of its own, and the labels take turns.
//
// Three figures. "instructions" is what the processor carried out for the page, in millions: the whole process, less one that
// loads no page. It says the same whatever else the machine is doing, so it is the one to compare; only macOS gives it here
// (/usr/bin/time -l). "cpu" is the processor's time and "ms" the clock's, between the two moments named; both grow with the
// load, which is written under the table. A cell is the median of the rounds; "x" is the median of the rounds' own ratios to
// the first label. The small DOM of the tests stands in for the browser's: its own work is in the figures of rows and counter.
//
// Every label must print the same and leave the same page: a difference is said, and the exit code is 1.
import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { openFrog } from "./frog.mjs";
import { pageOf } from "./weigh.mjs";

const here = path.dirname(fileURLToPath(import.meta.url));
// name -> [the folder frog is started in, the input]
const PROGRAMS = {
    hello: [path.join(here, "programs"), "hello.flet"],
    counter: [path.join(here, "counter"), "app.fletx"],
    numbers: [path.join(here, "speed"), "numbers.flet"],
    texts: [path.join(here, "speed"), "texts.flet"],
    records: [path.join(here, "speed"), "records.flet"],
    rows: [path.join(here, "speed/rows"), "app.fletx"],
};

// ---- One page, in a process of its own: prints what it measured as JSON.
async function measure(folder, name) {
    const { Event, install, parseHTML } = await import("../../../Tests/Froglet.Js.Tests/Web/dom/mini-dom.mjs");
    const page = folder ? pageOf(folder) : null, html = page ? readFileSync(path.join(folder, page), "utf8") : "<!doctype html><html><body></body></html>";
    const doc = parseHTML(html), win = install(doc, ""), said = [], times = {}, due = [];
    win.matchMedia = globalThis.matchMedia = () => ({ matches: false, addEventListener() {} });
    globalThis.froglet = { send() {} };
    // A timer runs as soon as the script before it has ended: a page shows its changes by one of 0 ms.
    globalThis.setTimeout = (f) => due.push(f);
    const drain = async () => { for (let quiet = 0; quiet < 4; quiet++) { await null; while (due.length) { due.shift()(); quiet = 0; } } };
    const now = () => { const { user, system } = process.cpuUsage(); return [Number(process.hrtime.bigint()) / 1e6, (user + system) / 1e3]; };
    const add = (what, from, to = now()) => { times[what] = (times[what] ?? [0, 0]).map((n, i) => n + to[i] - from[i]); };
    const write = console.log.bind(console);
    let began = null, first = null;
    console.log = (...words) => {
        const at = now(), line = words.join(" ");
        first ??= at;
        if (line === "begin") { began = now(); return; }
        if (began && line.startsWith("end")) { add("loop", began, at); began = null; }
        said.push(line);
    };
    console.error = (...words) => said.push(`! ${words.join(" ")}`);
    if (folder) {
        const script = page ? /<script type="module" src="([^"]+)"/.exec(html)?.[1] : null;
        if (!script) throw new Error(`${folder}: its page names no module`);
        const address = pathToFileURL(path.resolve(folder, script)).href, from = now();
        await import(address);
        const loaded = now();
        await drain();
        add("start", from, name === "hello" && first ? first : loaded);
    }
    if (name === "rows") {
        const click = async (what, where) => {
            const element = doc.querySelector(where), from = now();
            element.dispatchEvent(new Event("click", { bubbles: true }));
            await drain();
            add(what, from);
            const rows = doc.querySelectorAll("li");
            said.push(`${where}: ${doc.querySelector("#said").textContent}; ${rows.length} li, ${rows[0]?.getAttribute("id")}, chosen ${rows.filter((r) => r.getAttribute("class") === "chosen").map((r) => r.getAttribute("id"))}`);
        };
        await click("fill", "#fill");
        for (let i = 0; i < 50; i++) await click("click", `#row-${(i * 37) % 200}`);
        times.click = times.click.map((n) => n / 50);
        await click("turn", "#turn");
        await click("none", "#none");
    }
    write(JSON.stringify({ times, said }));
}

// ---- The rounds
async function compare(words) {
    const labels = [], pages = [];
    let work = null, rounds = 7, only = null;
    while (words.length) {
        const word = words.shift();
        if (word === "--work") work = path.resolve(words.shift());
        else if (word === "--rounds") rounds = Number(words.shift());
        else if (word === "--only") only = words.shift().split(",");
        else if (word === "--page") { const [, name, folder] = /^([\w-]+)=(.+)$/.exec(words.shift()); pages.push([name, folder]); }
        else { const [, label, place] = /^([\w.-]+)=(.+)$/.exec(word) ?? []; if (!label) { console.error(`not <label>=<frog or folder>: ${word}`); process.exit(2); } labels.push([label, path.resolve(place)]); }
    }
    if (!labels.length || !work) { console.error("usage: node speed.mjs <label>=<frog or built folder>... --work <folder> [--rounds 7] [--only a,b] [--page <name>=<folder>]..."); process.exit(2); }
    const names = Object.keys(PROGRAMS).filter((n) => !only || only.includes(n));
    const folderOf = {};
    for (const [label, place] of labels) {
        const isFrog = !statSync(place).isDirectory() || existsSync(path.join(place, "frog-worker.js"));
        folderOf[label] = (name) => path.join(isFrog ? path.join(work, label) : place, name);
        if (!isFrog) continue;
        const frog = await openFrog(place);
        for (const name of names) {
            const [folder, input] = PROGRAMS[name], out = folderOf[label](name);
            rmSync(out, { recursive: true, force: true });
            mkdirSync(path.dirname(out), { recursive: true });
            const { code, text } = await frog.run(["build", "--target", "web", input, "-o", out], { cwd: folder });
            if (code !== 0) { console.error(`${label}: ${name} does not build\n${text}`); process.exit(1); }
        }
        await frog.close();
    }
    const counts = process.platform === "darwin" && existsSync("/usr/bin/time");
    const one = (folder, name) => {
        // Without the option, Node reads a .js file that has no import and no export twice, to guess what it is.
        const typed = process.allowedNodeEnvironmentFlags.has("--experimental-default-type") ? ["--experimental-default-type=module"] : []; // Node 26 tells a module by its text
        const child = [process.execPath, ...typed, "--no-warnings", fileURLToPath(import.meta.url), "--one", folder, name];
        const { stdout, stderr, status } = counts ? spawnSync("/usr/bin/time", ["-l", ...child], { encoding: "utf8", maxBuffer: 1 << 26 }) : spawnSync(child[0], child.slice(1), { encoding: "utf8", maxBuffer: 1 << 26 });
        if (status !== 0) { console.error(`${name} in ${folder} stopped:\n${stderr}`); process.exit(1); }
        const { times, said } = JSON.parse(stdout.trim().split("\n").at(-1));
        return { times, said, instructions: counts ? Number(/(\d+)\s+instructions retired/.exec(stderr)?.[1]) / 1e6 : NaN };
    };
    const rows = [...names.map((name) => [name, (label) => folderOf[label](name)]), ...pages.map(([name, folder]) => [name, (label) => path.resolve(folder.replaceAll("{label}", label))])];
    const figures = new Map(), empty = [], loads = [os.loadavg()[0]];
    let wrong = 0;
    const keep = (row, label, value) => { if (!figures.has(row)) figures.set(row, Object.fromEntries(labels.map(([l]) => [l, []]))); figures.get(row)[label].push(value); };
    for (let round = 0; round < rounds; round++) {
        empty.push(one("", "nothing").instructions);
        for (const [name, folder] of rows) {
            const turns = round % 2 ? [...labels].reverse() : labels, said = {};
            for (const [label] of turns) {
                const { times, said: lines, instructions } = one(folder(label), name);
                said[label] = lines.join("\n");
                keep(`${name}, instructions`, label, instructions);
                for (const what in times) { keep(`${name}, ${what}, cpu`, label, times[what][1]); keep(`${name}, ${what}, ms`, label, times[what][0]); }
            }
            if (round === 0) for (const [label] of labels.slice(1)) if (said[label] !== said[labels[0][0]]) { wrong++; console.log(`${name}: ${label} does not do what ${labels[0][0]} does\n  ${labels[0][0]}: ${said[labels[0][0]].slice(0, 300)}\n  ${label}: ${said[label].slice(0, 300)}`); }
        }
        loads.push(os.loadavg()[0]);
    }
    const median = (list) => { const s = [...list].sort((a, b) => a - b), m = s.length >> 1; return s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2; };
    const none = median(empty), shown = (n) => (n >= 100 ? n.toFixed(0) : n >= 10 ? n.toFixed(1) : n.toFixed(2));
    console.log(`| page, what | unit |${labels.map(([l]) => ` ${l} |`).join("")}${labels.slice(1).map(([l]) => ` ${l}, x |`).join("")}`);
    console.log(`|---|---|${labels.map(() => "---|").join("")}${labels.slice(1).map(() => "---|").join("")}`);
    const table = {};
    for (const [row, by] of figures) {
        const parts = row.split(", "), unit = parts.pop(), less = unit === "instructions" ? none : 0;
        if (unit === "instructions" && !counts) continue;
        const values = labels.map(([l]) => by[l].map((n) => n - less));
        const ratios = values.slice(1).map((v) => median(v.map((n, i) => n / values[0][i])));
        table[row] = { medians: values.map(median), ratios };
        console.log(`| ${parts.join(", ")} | ${unit === "instructions" ? "M instructions" : unit === "cpu" ? "cpu ms" : "ms"} |${values.map((v) => ` ${shown(median(v))} |`).join("")}${ratios.map((r) => ` ${r.toFixed(2)} |`).join("")}`);
    }
    console.log(`\n${rounds} rounds by turns; load ${Math.min(...loads).toFixed(0)} to ${Math.max(...loads).toFixed(0)}; a process that loads no page: ${shown(none)} M instructions, taken off.`);
    mkdirSync(work, { recursive: true });
    writeFileSync(path.join(work, "speed.json"), JSON.stringify({ labels, rounds, loads, table }, null, 1));
    process.exit(wrong ? 1 : 0);
}

const words = process.argv.slice(2);
if (words[0] === "--one") { await measure(words[1], words[2]); process.exit(0); }
await compare(words);
