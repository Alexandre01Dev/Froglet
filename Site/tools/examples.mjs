// The examples of the site: examples/<page>/<name>/, a program and what it prints. They are read here, and --check runs
// them. Until `frog examples check` is on main, --check is a stopgap, not a second runner, and goes away with it.
import { spawn, spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { languageOf } from "./code-language.mjs";

/** An example's folder: { id, folder, meta (example.json), files, expected }, or { problems }. */
export function readExample(site, id) {
    const folder = path.join(site, "examples", ...id.split("/"));
    const about = path.join(folder, "example.json");
    if (!fs.existsSync(about)) return { problems: [`the example ${id} has no examples/${id}/example.json`] };
    const problems = [];
    const meta = JSON.parse(fs.readFileSync(about, "utf8"));
    if (meta.id !== id) problems.push(`examples/${id}/example.json: its id is ${meta.id}`);
    // Files of subfolders too (nested modules), named by their path from the example's folder.
    const walk = (dir, prefix) => fs.readdirSync(dir, { withFileTypes: true }).flatMap((entry) => (entry.isDirectory()
        ? walk(path.join(dir, entry.name), prefix + entry.name + "/") : [prefix + entry.name]));
    // The page of an example of a screen first, then its program, then the rest.
    const first = (name) => (name === "main.fletx" ? 0 : name === "main.flet" ? 1 : 2);
    const names = walk(folder, "").filter((name) => name !== "example.json" && name !== "expected.txt" && !name.endsWith(".DS_Store"))
        .sort((a, b) => first(a) - first(b) || a.localeCompare(b));
    if (!names.includes("main.flet")) problems.push(`examples/${id}: no main.flet`);
    const printed = path.join(folder, "expected.txt");
    const lines = (text) => text.replace(/\r\n?/g, "\n");
    const expected = lines(meta.expected ?? (fs.existsSync(printed) ? fs.readFileSync(printed, "utf8") : ""));
    return { id, folder, meta, expected, problems, files: names.map((name) => ({ name, text: lines(fs.readFileSync(path.join(folder, name), "utf8")) })) };
}

/** Why the page only shows an example, as a sentence (example.json, reason), or "". A name of code keeps its small letter. */
const reasonOf = ({ reason }) => (reason ? `${/^\w+\.\w/.test(reason) ? reason : reason[0].toUpperCase() + reason.slice(1)}${/[.!?]$/.test(reason) ? "" : "."}` : "");

/** All these sentences, once each: a page says them in its language (locales.mjs, the keys reason/…). */
export function reasons(site) {
    const folder = path.join(site, "examples");
    const found = fs.readdirSync(folder, { recursive: true }).filter((name) => path.basename(name) === "example.json").sort()
        .map((name) => fs.readFileSync(path.join(folder, name), "utf8")).filter((text) => text.includes('"reason"')).map((text) => reasonOf(JSON.parse(text)));
    return [...new Set(found)].filter(Boolean);
}

/**
 * What shell/bloc.fletx draws for an example (its record Block). answer is what the example does in a page (inpage.mjs),
 * null when the site is built without its runtime. address(code) is the way to the page of an error code, "" without one.
 */
export function exampleBlock(example, answer, address) {
    const { meta } = example;
    const way = answer?.way ?? "";
    return {
        id: example.id, files: example.files,
        // What an example that is wrong is told is shown beside its code, in the place of what a terminal would print.
        expected: answer?.wrong ? "" : answer?.printed ?? example.expected, stdin: meta.stdin ?? "", way,
        reason: way ? "" : reasonOf(meta),
        // The same words at the same line are said once: an emoji is two halves for the lexer, and each is unexpected.
        wrong: (answer?.wrong ?? []).map((one) => ({ ...one, message: one.message.toWellFormed() })).filter((one, at, all) => all.findIndex((other) => ["file", "line", "code", "message"].every((name) => other[name] === one[name])) === at).map(({ file, line, column, length, code, message }) => ({ file, line, column: column ?? 0, length: length ?? 0, code, message, address: address(code) })), ends: answer?.ends ?? "",
        // An exercise: what is added to the reader's program, and what it must then print (example.json, exercise).
        check: meta.exercise?.add ?? "", answer: meta.exercise?.prints ?? "",
    };
}

/** The same for code that is shown and not run: <Code text={"…"}/>. */
export const codeBlock = (text) => ({ id: "", files: [{ name: `code.${languageOf(text)}`, text }], expected: "", stdin: "", way: "", reason: "", wrong: [], ends: "", check: "", answer: "" });

export const needsVm = (meta) => meta.tiers?.[0] === "vm" || meta.budget != null || Boolean(meta.expectCodes?.includes("FLET5001"));

const trimmed = (text) => text.replace(/\r\n?/g, "\n").split("\n").map((line) => line.trimEnd()).join("\n").trimEnd();

/**
 * Runs an example with frog and gives what differs from what its folder says, [] when all is as it says. The code runner's
 * limits: 10 million instructions of the virtual machine unless the example sets its budget, and a minute. The frog
 * written in Froglet normally runs native code. A VM-only example or a budget requires its explicit VM mode.
 * Use a private copy so a program that writes a file leaves nothing in Site/.
 */
export async function runExample(frog, selfHosted, example) {
    const { meta } = example;
    const tier = (meta.tiers ?? ["vm"])[0];
    const budget = ["--max-instructions", String(meta.budget ?? 10_000_000)];
    const flags = selfHosted
        ? (needsVm(meta) ? ["--vm", ...budget] : [])
        : tier === "il" ? ["--il"] : tier === "native" ? ["--native"] : budget;
    const minute = process.platform === "win32" ? [] : ["sh", "-c", 'ulimit -t 60; exec "$@"', "sh"];
    const [command, ...words] = [...minute, frog, "run", ...flags, "main.flet"];
    // The copy is in the same project as the original: examples/project.pad, unless the example has its own.
    const place = fs.mkdtempSync(path.join(os.tmpdir(), "site-example-"));
    const cwd = path.join(place, ...example.id.split("/"));
    const project = path.join(example.folder, ...example.id.split("/").map(() => ".."), "project.pad");
    fs.cpSync(example.folder, cwd, { recursive: true });
    if (fs.existsSync(project)) fs.copyFileSync(project, path.join(place, "project.pad"));
    // A warning may only appear during a check. Verify it separately and still run the program.
    const warnings = meta.expectWarnings?.length
        ? spawnSync(frog, ["check", "--warnings", "--no-fix", "main.flet"], { cwd, encoding: "utf8", timeout: 60_000 })
        : null;
    const run = await new Promise((done) => {
        const child = spawn(command, words, { cwd, timeout: 60_000 });
        const said = { stdout: "", stderr: "" };
        for (const name of ["stdout", "stderr"]) child[name].on("data", (text) => { said[name] += text; });
        child.on("error", (error) => done({ ...said, error }));
        child.on("close", (status, signal) => done({ ...said, status, signal }));
        child.stdin.on("error", () => {});
        child.stdin.end(meta.stdin ?? "");
    });
    fs.rmSync(place, { recursive: true, force: true, maxRetries: 3 });
    const name = `example ${example.id}`;
    if (run.error) return [`${name}: ${run.error.message}`];
    const problems = [];
    if (warnings) {
        if (warnings.status !== 0) problems.push(`${name}: warning check failed: ${warnings.error?.message ?? warnings.stderr}`);
        for (const code of meta.expectWarnings) {
            if (!(warnings.stdout + warnings.stderr).includes(code)) problems.push(`${name}: check --warnings did not report ${code}`);
        }
    }
    const exit = meta.expectExit ?? 0;
    if (run.status !== exit) problems.push(`${name}: ${run.signal ? `stopped by ${run.signal}` : `exit ${run.status}`}, expected ${exit}\n${run.stdout}${run.stderr}`);
    for (const code of meta.expectCodes ?? []) {
        if (!(run.stdout + run.stderr).includes(code)) problems.push(`${name}: ${code} was not reported`);
    }
    // DEW source markers contain the absolute path of this disposable copy.
    // Keep shader text, filenames and line numbers significant.
    const actual = run.stdout.replace(/^([ \t]*\/\/ [\w.]+, )(.+\.dew)(:\d+)(?=\r?$)/gm,
        (line, prefix, file, number) => path.dirname(file) === cwd
            ? prefix + path.basename(file) + number : line);
    if (exit === 0 && trimmed(actual) !== trimmed(example.expected)) problems.push(`${name}: printed\n${run.stdout}\nexpected\n${example.expected}`);
    return problems;
}
