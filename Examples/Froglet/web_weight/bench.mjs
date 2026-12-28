// bench.mjs: builds a set of programs with a frog and says what a browser loads for each: the JavaScript, the machine (what
// the frog brings), the CSS and the HTML, raw, with gzip -9 and with brotli 11 (weigh.mjs).
//
//   node bench.mjs <frog> <work folder> [<name>=<project folder>:<input>]... [options]
//
//   <frog>                a native frog, or the folder Site/design/page-compiler/build.sh writes (frog.mjs)
//   <name>=<folder>:<input>   a program that lives elsewhere: its folder is copied into the work folder, and built there with
//                         `frog build --target web <input>`
//   --only a,b            only these programs
//   --keep-all, --no-direct-js   builds with that option of frog: nothing cut, or bytecode with its machine
//   --page-compiler       adds the compiler that a page of the site holds (Site/design/page-compiler/assemble.sh HEAD)
//   --against <file>      a weights.json of an earlier run: each total is set beside that one's
//   --weigh-only          weighs what the work folder already holds
//
// The work folder gets out/<name>/ (what frog wrote), out/<name>.log (what it said) and weights.json. Exit 1 when a program
// does not build.
import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { openFrog } from "./frog.mjs";
import { KINDS, cell, number, rememberSizes, table, weigh } from "./weigh.mjs";

const here = path.dirname(fileURLToPath(import.meta.url)), examples = path.dirname(here), root = path.resolve(here, "../../..");

// name -> [the folder frog is started in, the input]
export const SET = {
    hello: [path.join(here, "programs"), "hello.flet"],
    counter: [path.join(here, "counter"), "app.fletx"],
    filter: [path.join(here, "filter"), "app.fletx"],
    "shared-store": [path.join(examples, "fletx/shared-store"), "app.fletx"],
    "include-html": [path.join(examples, "web_one_runtime"), "main.flet"],
};

const options = { only: null, form: [], pageCompiler: false, against: null, weighOnly: false }, words = [];
for (let args = process.argv.slice(2); args.length;) {
    const word = args.shift();
    if (word === "--only") options.only = args.shift().split(",");
    else if (word === "--against") options.against = args.shift();
    else if (word === "--keep-all" || word === "--no-direct-js") options.form.push(word);
    else if (word === "--page-compiler") options.pageCompiler = true;
    else if (word === "--weigh-only") options.weighOnly = true;
    else words.push(word);
}
const [given, workGiven, ...elsewhere] = words;
if (!workGiven) { console.error("usage: node bench.mjs <frog> <work folder> [<name>=<project folder>:<input>]... [--only a,b] [--against weights.json] [--keep-all | --no-direct-js] [--page-compiler] [--weigh-only]"); process.exit(1); }
const work = path.resolve(workGiven);
mkdirSync(path.join(work, "out"), { recursive: true });
rememberSizes(path.join(work, "sizes.json"));

const set = Object.entries(SET);
const wanted = (name) => !options.only || options.only.includes(name);
for (const word of elsewhere) {
    const [, name, folder, input] = /^([\w-]+)=(.+):([^:]+)$/.exec(word) ?? [];
    if (!name) { console.error(`not <name>=<project folder>:<input>: ${word}`); process.exit(1); }
    const copy = path.join(work, "src", name);
    if (wanted(name) && !options.weighOnly) { rmSync(copy, { recursive: true, force: true }); cpSync(folder, copy, { recursive: true }); }
    set.push([name, [copy, input]]);
}
if (options.pageCompiler) {
    const sources = path.join(work, "src/page-compiler");
    if (wanted("page-compiler") && !options.weighOnly) execFileSync("bash", [path.join(root, "Site/design/page-compiler/assemble.sh"), "HEAD", sources], { env: { ...process.env, REPO: root }, stdio: "inherit" });
    set.push(["page-compiler", [sources, "main.flet"]]);
}

const frog = options.weighOnly ? null : await openFrog(given), weights = {}, failed = [];
for (const [name, [folder, input]] of set) {
    if (!wanted(name)) continue;
    const out = path.join(work, "out", name);
    let said = "";
    if (frog) {
        rmSync(out, { recursive: true, force: true });
        const { code, text, ms } = await frog.run(["build", "--target", "web", input, "-o", out, ...options.form], { cwd: folder });
        writeFileSync(out + ".log", text);
        said = `built in ${(ms / 1000).toFixed(1)} s, load ${os.loadavg()[0].toFixed(0)}`;
        if (code !== 0) { failed.push(name); console.log(`\n${name}: frog build exited ${code}\n${text.trim().split("\n").slice(0, 8).map((l) => "  " + l).join("\n")}`); continue; }
    }
    if (!existsSync(out)) continue;
    weights[name] = weigh(out);
    console.log(`\n${name} (${[weights[name].page ?? "no page", said].filter(Boolean).join(", ")})\n${table(weights[name])}`);
}
await frog?.close();
writeFileSync(path.join(work, "weights.json"), JSON.stringify(weights, null, 1));

const before = options.against ? JSON.parse(readFileSync(options.against, "utf8")) : null;
const change = (name) => {
    const old = before[name]?.total, now = weights[name].total;
    return old ? `${number(old[1])} → ${number(now[1])} (${now[1] <= old[1] ? "−" : "+"}${Math.abs(100 * (now[1] / old[1] - 1)).toFixed(1)} %)` : "–";
};
const later = Object.values(weights).some((w) => w.kinds.later[0] > 0), kinds = KINDS.filter((k) => k !== "later" || later);
console.log(`\nBytes raw / gzip -9 / brotli 11.\n`);
console.log(`| program | ${kinds.map((k) => k === "css" || k === "html" ? k.toUpperCase() : k).join(" | ")} | total |${before ? " gzip, before → now |" : ""}`);
console.log(`|---|${kinds.map(() => "---|").join("")}---|${before ? "---|" : ""}`);
for (const name in weights) console.log(`| ${name} | ${kinds.map((k) => cell(weights[name].kinds[k])).join(" | ")} | ${cell(weights[name].total)} |${before ? ` ${change(name)} |` : ""}`);
if (failed.length) { console.log(`\n${failed.length} did not build: ${failed.join(", ")}`); process.exitCode = 1; }
