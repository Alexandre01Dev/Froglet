// compiler.mjs: the largest page there is, in both forms. The compiler that a page of the site holds (Site/design/page-compiler, 8,000
// functions) is written as JavaScript alone, compiles every example of the documentation, and must answer what the same module on the
// machine's runtime answers: the module, its places, its style sheets, the errors with their places and their help.
//
//   node check/compiler.mjs <frog> <work folder> [--examples=<folder>] [--every=<n>]
//
// <frog>       the native frog, or the folder of the command line as JavaScript (../frog.mjs). Two builds: two minutes, 2 GB.
// --examples   Site/examples of this repository, unless said          --every=8   one example in eight
//
// The machine itself takes seconds for each example: its module is translated once instead (translate.mjs, instruction by instruction, on
// the same runtime), as the site does. A small page does not show all that the writer of JavaScript does to a large one.
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync } from "node:fs";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { Worker, isMainThread, parentPort, workerData } from "node:worker_threads";
import { openFrog } from "../frog.mjs";

if (!isMainThread) {
    const { call } = await import(pathToFileURL(workerData.script).href);
    for (const { files, entry } of workerData.programs) {
        for (const [name, text] of files) call("pageAddFile", `/${name}`, text);
        let answer;
        try { answer = String(call("pageCompile", `/${entry}`)); } catch (error) { answer = `stopped: ${error?.code ?? error?.v?.c ?? error?.t ?? error}`; }
        for (const [name] of files) call("pageRemoveFile", `/${name}`);
        parentPort.postMessage(answer.replace(/,"times":\[.*?\](?=[,}])/s, "")); // how long each step took
    }
    process.exit(0);
}

const flags = new Map(process.argv.slice(2).filter((a) => a.startsWith("--")).map((a) => a.slice(2).split("="))), [frogPath, workPath] = process.argv.slice(2).filter((a) => !a.startsWith("--"));
if (!workPath) { console.error("usage: node compiler.mjs <frog> <work folder> [--examples=<folder>] [--every=<n>]"); process.exit(2); }
const REPO = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../../.."), SITE = path.join(REPO, "Site/design/page-compiler"), work = path.resolve(workPath);
const examples = path.resolve(flags.get("examples") ?? path.join(REPO, "Site/examples")), sources = path.join(work, "sources");
mkdirSync(work, { recursive: true });
execFileSync("bash", [path.join(SITE, "assemble.sh"), "HEAD", sources], { env: { ...process.env, REPO }, stdio: "inherit" });
const frog = await openFrog(frogPath);
for (const [form, options] of [["machine", ["--no-direct-js"]], ["direct", []]]) {
    rmSync(path.join(work, form), { recursive: true, force: true });
    const { code, text, ms } = await frog.run(["build", "--target", "web", "main.flet", "-o", path.join(work, form), ...options], { cwd: sources });
    if (code !== 0 || (form === "direct" && existsSync(path.join(work, form, "froglet-vm.js")))) { console.error(text); process.exit(1); }
    console.log(`${form}: ${readFileSync(path.join(work, form, "page_compiler.js")).length} bytes, built in ${(ms / 1000).toFixed(0)} s`);
}
await frog.close();
const node = (...words) => execFileSync(process.execPath, words, { stdio: ["ignore", "ignore", "inherit"] });
node(path.join(SITE, "runtime.mjs"), path.join(REPO, "Froglet.Js/Web/froglet-lib.js"), path.join(REPO, "Tools/FrogCliSelfHost/web/froglet-vm.js"), path.join(work, "runtime.mjs"));
node(path.join(SITE, "stage1.mjs"), path.join(work, "machine/page_compiler.js"), sources, path.join(work, "compiler.json"));
node(path.join(SITE, "translate.mjs"), path.join(work, "compiler.json"), path.join(work, "runtime.mjs"), path.join(work, "compiler.mjs"));

const programs = [];
const look = (folder) => {
    const entries = readdirSync(folder, { withFileTypes: true });
    if (!entries.some((e) => e.name === "example.json")) { for (const e of entries) if (e.isDirectory()) look(path.join(folder, e.name)); return; }
    const files = entries.filter((e) => e.isFile() && /\.(fletx?|moss|dew|html|css|pad)$/.test(e.name)).map((e) => [e.name, readFileSync(path.join(folder, e.name), "utf8")]);
    programs.push({ name: path.relative(examples, folder), files, entry: ["main.fletx", "app.fletx", "main.flet"].find((n) => files.some(([name]) => name === n)) });
};
look(examples);
const some = programs.filter((p, i) => p.entry && i % Number(flags.get("every") ?? 1) === 0);
/** The answers of one form, up to the program that a minute is not enough for. */
const answers = (script) => new Promise((resolve, reject) => {
    const out = [], thread = new Worker(fileURLToPath(import.meta.url), { workerData: { script, programs: some }, resourceLimits: { stackSizeMb: 60, maxOldGenerationSizeMb: 3000 } });
    let timer;
    const wait = () => { clearTimeout(timer); timer = setTimeout(() => { thread.terminate(); out.push("(it never ended)"); resolve(out); }, 60_000); };
    thread.on("message", (answer) => { out.push(answer); wait(); }).on("error", reject).on("exit", () => { clearTimeout(timer); resolve(out); });
    wait();
});
const machine = await answers(path.join(work, "compiler.mjs")), direct = await answers(path.join(work, "direct/page_compiler.js"));
let bad = 0;
for (const [i, { name }] of some.entries()) {
    if (machine[i] === direct[i]) continue;
    if (++bad > 5) continue;
    const at = [...(machine[i] ?? "")].findIndex((c, k) => c !== direct[i]?.[k]);
    console.log(`GAP ${name}\n    machine  ${(machine[i] ?? "(nothing)").slice(Math.max(0, at - 60), at + 120)}\n    direct   ${(direct[i] ?? "(nothing)").slice(Math.max(0, at - 60), at + 120)}`);
}
console.log(`${some.length} examples compiled by both: ${some.length - bad} answers are the same`);
process.exit(bad ? 1 : 0);
