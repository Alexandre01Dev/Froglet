// Builds the documentation site: node Site/tools/build.mjs [--frog <frog>] [--out <folder>] [--lang en] [page ...]
//
// For each written page (content/<lang>/<page>.fletx, or the pages named), it writes gen/current.flet, the module
// the shell reads the page's title, level, neighbours and examples from, then runs `frog build --target web` on the
// page into <out>/<lang>/ (in a staging folder, .stage/<process>/: errors name the staged copies). Links are checked against coverage/pages.tsv, examples
// against examples/<id>/. It writes <out>/coderun-examples.json, the manifest of every example the site shows, which
// the code runner's `frog examples check` runs in CI.
//
// Until `frog examples check` is on main, --check runs each example with `frog run` and compares its output and exit
// code to example.json; it is a stopgap, not a second runner, and goes away with it.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const args = process.argv.slice(2);
const option = (name, fallback) => {
    const at = args.indexOf(name);
    if (at < 0) return fallback;
    const value = args[at + 1];
    args.splice(at, 2);
    return value;
};
const flag = (name) => {
    const at = args.indexOf(name);
    if (at < 0) return false;
    args.splice(at, 1);
    return true;
};
const frog = option("--frog", process.env.FROG ?? "frog");
const out = path.resolve(option("--out", path.join(site, "..", "site-out")));
const lang = option("--lang", "en");
const check = flag("--check");

const problems = [];
const pages = fs.readFileSync(path.join(site, "coverage", "pages.tsv"), "utf8").split(/\r?\n/).slice(1)
    .filter((line) => line.trim()).map((line) => {
        const [id, level, title] = line.split("\t");
        return { id, level, title };
    });
const byId = new Map(pages.map((page) => [page.id, page]));
const glossaryFile = path.join(site, "coverage", "glossary.tsv");
const glossary = new Set(fs.existsSync(glossaryFile)
    ? fs.readFileSync(glossaryFile, "utf8").split(/\r?\n/).slice(1).map((line) => line.split("\t")[0]).filter(Boolean)
    : []);
const part = (id) => id.split("/")[0];
const content = path.join(site, "content", lang);
// Where each diagnostic code is explained, read from the generated diagnostics index: <Diag code="…"/> links there.
const diagIndex = path.join(content, "reference", "diagnostics", "index.fletx");
const diagPages = new Map();
if (fs.existsSync(diagIndex)) {
    for (const match of fs.readFileSync(diagIndex, "utf8").matchAll(/href\("(reference\/diagnostics\/[a-z-]+)"\) \+ "#([A-Za-z0-9]+)"/g)) {
        if (!diagPages.has(match[2])) diagPages.set(match[2], match[1]);
    }
}

const wanted = args.length > 0 ? args : pages.map((page) => page.id)
    .filter((id) => fs.existsSync(path.join(content, id + ".fletx")));

const literal = (text) => '"' + text.replace(/\r\n?/g, "\n").replace(/\\/g, "\\\\").replace(/"/g, '\\"')
    .replace(/\$/g, "\\$").replace(/\n/g, "\\n").replace(/\t/g, "\\t") + '"';

function readExample(id, page) {
    const folder = path.join(site, "examples", ...id.split("/"));
    const jsonFile = path.join(folder, "example.json");
    if (!fs.existsSync(jsonFile)) {
        problems.push(`${page}: example ${id} has no examples/${id}/example.json`);
        return null;
    }
    const meta = JSON.parse(fs.readFileSync(jsonFile, "utf8"));
    if (meta.id !== id) problems.push(`examples/${id}/example.json: its id is ${meta.id}`);
    // Files of subfolders too (nested modules), named by their path from the example's folder.
    const walk = (dir, prefix) => fs.readdirSync(dir).flatMap((name) => fs.statSync(path.join(dir, name)).isDirectory()
        ? walk(path.join(dir, name), prefix + name + "/") : [prefix + name]);
    const names = walk(folder, "").filter((name) => name !== "example.json" && name !== "expected.txt")
        .sort((a, b) => (a === "main.flet" ? -1 : b === "main.flet" ? 1 : a.localeCompare(b)));
    if (!names.includes("main.flet")) problems.push(`examples/${id}: no main.flet`);
    const expectedFile = path.join(folder, "expected.txt");
    const expected = meta.expected ?? (fs.existsSync(expectedFile) ? fs.readFileSync(expectedFile, "utf8") : "");
    const files = names.map((name) => ({ name, text: fs.readFileSync(path.join(folder, name), "utf8") }));
    return { id, folder, meta, files, expected: expected.replace(/\r\n?/g, "\n") };
}

function moduleFor(page, examples, linked, diags) {
    const lines = [
        "// Written by Site/tools/build.mjs for the page being built: its data from coverage/pages.tsv and its examples.",
        "// Do not edit, do not commit.",
        `export fun pageId(): String { return ${literal(page.id)}; }`,
        `export fun pageTitle(): String { return ${literal(page.title)}; }`,
        `export fun pageLevel(): String { return ${literal(page.level[0].toUpperCase() + page.level.slice(1))}; }`,
        "export fun titleOf(id: String): String {",
        ...[...linked].map((id) => `    if (id == ${literal(id)}) { return ${literal(byId.get(id)?.title ?? id)}; }`),
        "    return id;",
        "}",
        "export fun partPages(): List<String> {",
        `    var pages: List<String> = [${pages.filter((other) => part(other.id) === part(page.id)).map((other) => literal(other.id)).join(", ")}];`,
        "    return pages;",
        "}",
        "export fun diagPage(code: String): String {",
        ...[...diags].map((code) => `    if (code == ${literal(code)}) { return ${literal(diagPages.get(code))}; }`),
        '    return "reference/diagnostics/index";',
        "}",
        "export fun exampleFiles(id: String): List<String> {",
        ...examples.map((example) => `    if (id == ${literal(example.id)}) { var files: List<String> = [${example.files.map((file) => literal(file.name)).join(", ")}]; return files; }`),
        "    var none: List<String> = [];",
        "    return none;",
        "}",
        "export fun exampleText(id: String, file: String): String {",
        ...examples.flatMap((example) => example.files.map((file) =>
            `    if (id == ${literal(example.id)} && file == ${literal(file.name)}) { return ${literal(file.text)}; }`)),
        '    return "";',
        "}",
        "export fun exampleExpected(id: String): String {",
        ...examples.map((example) => `    if (id == ${literal(example.id)}) { return ${literal(example.expected)}; }`),
        '    return "";',
        "}",
        "export fun exampleRunsOff(id: String): String? {",
        ...examples.filter((example) => example.meta.run === false).map((example) => `    if (id == ${literal(example.id)}) { return "off"; }`),
        "    return null;",
        "}",
        "export fun exampleReason(id: String): String? {",
        ...examples.filter((example) => example.meta.reason).map((example) => `    if (id == ${literal(example.id)}) { return ${literal(example.meta.reason)}; }`),
        "    return null;",
        "}",
        "",
    ];
    return lines.join("\n");
}

// Markup trims text as JSX does: a line break and the blanks around it vanish, and two lines of text are joined by one
// space. So "named\n<code>x</code>" reads "namedx". Returns the lines (1-based) where running text meets an inline
// element across a line break.
const inline = "code|strong|em|b|i|a|kbd|Term|Xref|Diag";
function lostSpaces(source) {
    const lines = source.split(/\r?\n/).map((line) => line.trim());
    const startsInline = new RegExp(`^<(${inline})[\\s>/]`);
    // Text after the element on the same line ("</code>, the") begins a text node, whose lines are joined by a space.
    const endsInline = new RegExp(`(</(${inline})>|<(${inline})\\b[^<>]*/>)$`);
    const isText = (line) => line.length > 0 && !line.startsWith("<") && !line.startsWith("{") && !line.startsWith("//") && !/[;{}]$/.test(line);
    const endsText = (line) => line.length > 0 && !/>$/.test(line) && !/[;{}]$/.test(line) && !line.startsWith("//");
    const found = [];
    for (let at = 1; at < lines.length; at++) {
        const before = lines[at - 1];
        const line = lines[at];
        if (startsInline.test(line) && endsText(before)) found.push(at + 1);
        else if (endsInline.test(before) && isText(line)) found.push(at);
    }
    return found;
}

// The code runner's limits: 10 million VM instructions unless the example sets its budget, and a wall-clock bound.
function runExample(example) {
    if (example.meta.run === false) return;
    const tier = (example.meta.tiers ?? ["vm"])[0];
    const flags = tier === "il" ? ["--il"] : tier === "native" ? ["--native"]
        : ["--max-instructions", String(example.meta.budget ?? 10_000_000)];
    const run = spawnSync(frog, ["run", ...flags, "main.flet"],
        { cwd: example.folder, encoding: "utf8", input: example.meta.stdin ?? "", timeout: 60_000 });
    if (run.error) problems.push(`example ${example.id}: ${run.error.message}`);
    const exit = run.status;
    const wantExit = example.meta.expectExit ?? 0;
    if (exit !== wantExit) problems.push(`example ${example.id}: exit ${exit}, expected ${wantExit}\n${run.stdout}${run.stderr}`);
    const said = (run.stdout ?? "") + (run.stderr ?? "");
    for (const code of example.meta.expectCodes ?? []) {
        if (!said.includes(code)) problems.push(`example ${example.id}: ${code} was not reported`);
    }
    if (wantExit === 0) {
        const norm = (text) => text.replace(/\r\n?/g, "\n").split("\n").map((line) => line.trimEnd()).join("\n").trimEnd();
        if (norm(run.stdout) !== norm(example.expected)) {
            problems.push(`example ${example.id}: printed\n${run.stdout}\nexpected\n${example.expected}`);
        }
    }
}

const manifest = [];
// Each page is built alone in a staging folder of this process (two builds may run at once): a copy of project.pad
// and shell/, the module gen/current.flet written for the page, and the page at its own path under pages/ (so its
// links are right). The web build writes an application's page only when it builds a folder, hence pages/.
const stage = path.join(site, ".stage", String(process.pid));
fs.rmSync(stage, { recursive: true, force: true });
fs.mkdirSync(path.join(stage, "shell", "gen"), { recursive: true });
fs.copyFileSync(path.join(site, "project.pad"), path.join(stage, "project.pad"));
for (const name of fs.readdirSync(path.join(site, "shell"))) {
    if (fs.statSync(path.join(site, "shell", name)).isFile()) fs.copyFileSync(path.join(site, "shell", name), path.join(stage, "shell", name));
}
for (const id of wanted) {
    const page = byId.get(id);
    if (!page) {
        problems.push(`${id}: not in coverage/pages.tsv`);
        continue;
    }
    const source = fs.readFileSync(path.join(content, id + ".fletx"), "utf8");
    const exampleIds = [...source.matchAll(/<Example\s+id="([^"]+)"/g)].map((match) => match[1]);
    const examples = exampleIds.map((exampleId) => readExample(exampleId, id)).filter(Boolean);
    const linked = new Set(pages.filter((other) => part(other.id) === part(id)).map((other) => other.id));
    const targets = [
        ...[...source.matchAll(/<Xref\s+page="([^"]+)"/g)].map((match) => match[1]),
        ...[...source.matchAll(/href\("([^"]+)"\)/g)].map((match) => match[1]),
        ...[...source.matchAll(/needs=\{\[([^\]]*)\]\}/g)].flatMap((match) => [...match[1].matchAll(/"([^"]+)"/g)].map((m) => m[1])),
    ];
    for (const target of targets) {
        if (!byId.has(target)) problems.push(`${id}: links to ${target}, which is not a page of the site`);
        linked.add(target);
    }
    for (const term of new Set([...source.matchAll(/<Term\s+id="([^"]+)"/g)].map((match) => match[1]))) {
        if (!glossary.has(term)) problems.push(`${id}: <Term id="${term}"> has no entry in coverage/glossary.tsv (add it: node Site/tools/glossary.mjs --add <file>)`);
    }
    const diags = new Set([...source.matchAll(/<Diag\s+code="([^"]+)"/g)].map((match) => match[1]));
    for (const code of diags) {
        if (!diagPages.has(code)) problems.push(`${id}: <Diag code="${code}"> is not in the diagnostics index`);
    }
    problems.push(...lostSpaces(source).map((line) => `${id}.fletx:${line}: an inline element starts or ends a line of running text; markup drops the line break there, and the space with it: move the break between two words`));
    fs.writeFileSync(path.join(stage, "shell", "gen", "current.flet"), moduleFor(page, examples, linked, [...diags].filter((code) => diagPages.has(code))));
    const pagesDir = path.join(stage, "pages");
    fs.rmSync(pagesDir, { recursive: true, force: true });
    fs.mkdirSync(path.join(pagesDir, path.dirname(id)), { recursive: true });
    fs.copyFileSync(path.join(content, id + ".fletx"), path.join(pagesDir, id + ".fletx"));
    const build = spawnSync(frog, ["build", "--target", "web", pagesDir, "-o", path.join(out, lang)],
        { cwd: stage, encoding: "utf8" });
    if (build.status !== 0) problems.push(`${id}: frog build failed\n${build.stdout}${build.stderr}`);
    else console.log(`built ${lang}/${id}`);
    for (const example of examples) {
        manifest.push({ page: id, ...example.meta, files: example.files, expected: example.expected });
        if (check) runExample(example);
    }
}
fs.rmSync(stage, { recursive: true, force: true });
try { fs.rmdirSync(path.join(site, ".stage")); } catch { /* another build is still using it */ }
fs.mkdirSync(out, { recursive: true });
fs.writeFileSync(path.join(out, "coderun-examples.json"), JSON.stringify({ version: 1, examples: manifest }, null, 2));
if (problems.length > 0) {
    console.error(problems.join("\n\n"));
    process.exit(1);
}
console.log(`${wanted.length} pages, ${manifest.length} examples${check ? " run" : ""}`);
