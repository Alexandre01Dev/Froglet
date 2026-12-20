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
// --runner <folder>: the published playground runtime (dotnet publish Web/Froglet.Playground.Wasm -c Release; its
// wwwroot), copied to <out>/<lang>/runner/ so that "Run" works in the page (shell/web/coderun.js). Without it the
// pages still build; a block's Run then says that no runner answered.
const runner = option("--runner", process.env.FROGLET_RUNNER ?? "");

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

// The Book's parts (coverage/parts.tsv): a numeral, a title, a blurb and its chapters, "id@branch" for a chapter that
// waits on a branch. A chapter's number is the number its id starts with (book/13-iterators is chapter 13).
const bookParts = fs.readFileSync(path.join(site, "coverage", "parts.tsv"), "utf8").split(/\r?\n/).slice(1)
    .filter((line) => line.trim()).map((line) => {
        const [numeral, title, blurb, chapters] = line.split("\t");
        const list = chapters.trim().split(/\s+/).map((entry) => {
            const [id, branch] = entry.split("@");
            return { id, branch: branch ?? "" };
        });
        return { numeral, title, blurb, chapters: list };
    });
const partOf = new Map(bookParts.flatMap((p) => p.chapters.map((c) => [c.id, p])));
const branchOf = new Map(bookParts.flatMap((p) => p.chapters.map((c) => [c.id, c.branch])));
const chapterNumber = (id) => (/^book\/(\d+)-/.exec(id)?.[1] ?? "").replace(/^0/, "");
const shortTitle = (id) => (byId.get(id)?.title ?? id).split(":")[0];
const sectionOf = (id) => id === "index" ? "home" : ["book", "notes", "std", "tools"].includes(part(id)) ? part(id) : "reference";
const partNames = { reference: "Language reference", ffi: "FFI and embedding", backends: "Backends", web: "The web",
    security: "Security", platforms: "Platforms", workbench: "Language workbench", perf: "Performance and memory",
    internals: "How Froglet works", selfhost: "Self-hosting", history: "How Froglet was made", changelog: "Changelog",
    contributing: "Contributing", std: "The standard library", tools: "The frog tool", notes: "Field Notes" };
// The pages of the rail beside a page, and the words above them.
function rail(id) {
    const chapterPart = partOf.get(id);
    if (chapterPart) return { kicker: `Part ${chapterPart.numeral} · ${chapterPart.title}`, pages: chapterPart.chapters.map((c) => c.id) };
    if (part(id) === "book") return { kicker: "The Book", pages: pages.filter((p) => part(p.id) === "book" && !partOf.has(p.id)).map((p) => p.id) };
    if (!id.includes("/")) return { kicker: "Froglet", pages: [] };
    return { kicker: partNames[part(id)] ?? byId.get(part(id) + "/index")?.title ?? part(id), pages: pages.filter((p) => part(p.id) === part(id)).map((p) => p.id) };
}
const railLabel = (id) => partOf.has(id) ? `${chapterNumber(id)} · ${shortTitle(id)}` : (byId.get(id)?.title ?? id);
// The page before and after this one: the Book in its reading order, any other part in the order of its rail.
function neighbours(id) {
    const order = part(id) === "book" ? pages.filter((p) => part(p.id) === "book").map((p) => p.id) : rail(id).pages;
    const at = order.indexOf(id);
    const prev = at > 0 ? order[at - 1] : "";
    const next = at >= 0 && at + 1 < order.length ? order[at + 1] : "";
    const nextPart = partOf.get(next);
    const nextHint = nextPart && nextPart !== partOf.get(id) ? `Next, Part ${nextPart.numeral}` : "Next";
    return { prev, next, prevHint: "Previous", nextHint };
}
// The sections of a page: its <h2> headings as plain text, and the id each gets in the staged copy.
const headingText = (inner) => inner.replace(/\{"([^"]*)"\}/g, "$1").replace(/<[^>]+>/g, "").replace(/\s+/g, " ").trim();
const slug = (text) => text.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, "") || "section";
// A heading of the page starts its line: an <h2> inside a string (a <Code> sample) is text, not a section.
function sections(source) {
    return [...source.matchAll(/^(\s*)<h2>([\s\S]*?)<\/h2>/gm)].map((match) => headingText(match[2])).filter(Boolean);
}
function withHeadingIds(source) {
    return source.replace(/^(\s*)<h2>([\s\S]*?)<\/h2>/gm, (all, indent, inner) => `${indent}<h2 id="${slug(headingText(inner))}">${inner}</h2>`);
}
// About how long the page takes to read: its words at 230 a minute, half a minute an example.
function readTime(source, examples) {
    const words = source.replace(/<[^>]+>/g, " ").replace(/\{[^}]*\}/g, " ").split(/\s+/).filter((w) => /[a-z]/i.test(w)).length;
    return `${Math.max(1, Math.round(words / 230 + examples / 2))} min read`;
}
const escapeHtml = (text) => text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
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

// Why the runner in the page (the playground runtime) cannot run an example, or null when it can. The build still
// runs every example with frog; the page shows the expected output with this reason instead of a Run that would fail.
function browserReason(example) {
    const meta = example.meta;
    const code = example.files.filter((file) => file.name.endsWith(".flet")).map((file) => file.text).join("\n");
    if (example.files.some((file) => file.name.includes("/"))) return "It has modules in folders, which the runner in this page does not take: run it with frog run.";
    if ((meta.caps ?? []).length > 0) return `It needs the capability ${meta.caps.join(", ")}, which a page does not grant: run it with frog run.`;
    if ((meta.packages ?? []).length > 0) return "It uses packages, which the runner in this page does not install: run it with frog run.";
    if (/\b(?:include|import)\s+std\.json\b/.test(code)) return "It uses std.json, which the runner in this page does not have yet: run it with frog run.";
    if (/\bWorker\s*\./.test(code)) return "It starts workers, which the runner in this page cannot: run it with frog run.";
    if (/\bextern\b|\bnative\s+c\b/.test(code)) return "It calls C, which a page cannot: run it with frog run.";
    return null;
}

function moduleFor(page, examples, linked, diags, source) {
    const own = rail(page.id);
    const near = neighbours(page.id);
    const heads = [...new Set(sections(source))];
    const strings = (list) => `var list: List<String> = [${list.map(literal).join(", ")}]; return list;`;
    const ifChain = (name, entries, fallback) => [`export fun ${name}(id: String): String {`,
        ...entries.map(([key, value]) => `    if (id == ${literal(key)}) { return ${literal(value)}; }`), `    return ${literal(fallback)};`, "}"];
    const listChain = (name, entries) => [`export fun ${name}(id: String): List<String> {`,
        ...entries.map(([key, value]) => `    if (id == ${literal(key)}) { ${strings(value)} }`), "    var none: List<String> = [];", "    return none;", "}"];
    const bookIds = bookParts.flatMap((p) => p.chapters.map((c) => c.id));
    const extra = [
        `export fun section(): String { return ${literal(sectionOf(page.id))}; }`,
        `export fun railKicker(): String { return ${literal(own.kicker)}; }`,
        `export fun railPages(): List<String> { ${strings(own.pages)} }`,
        ...ifChain("railLabel", [...new Set([...own.pages, near.prev, near.next, ...bookIds].filter(Boolean))].map((id) => [id, railLabel(id)]), ""),
        `export fun headings(): List<String> { ${strings(heads)} }`,
        ...ifChain("headingId", heads.map((h) => [h, slug(h)]), "section"),
        `export fun chapterKicker(): String { return ${literal(partOf.has(page.id) ? "Chapter " + chapterNumber(page.id) : "")}; }`,
        `export fun prevPage(): String { return ${literal(near.prev)}; }`,
        `export fun nextPage(): String { return ${literal(near.next)}; }`,
        `export fun prevHint(): String { return ${literal(near.prevHint)}; }`,
        `export fun nextHint(): String { return ${literal(near.nextHint)}; }`,
        `export fun readTime(): String { return ${literal(readTime(source, examples.length))}; }`,
        `export fun partNumerals(): List<String> { ${strings(bookParts.map((p) => p.numeral))} }`,
        ...ifChain("partTitle", bookParts.map((p) => [p.numeral, p.title]), ""),
        ...ifChain("partBlurb", bookParts.map((p) => [p.numeral, p.blurb]), ""),
        ...listChain("partChapters", bookParts.map((p) => [p.numeral, p.chapters.map((c) => c.id)])),
        ...ifChain("chapterNumber", bookIds.map((id) => [id, chapterNumber(id)]), ""),
        ...ifChain("chapterBranch", bookIds.map((id) => [id, branchOf.get(id) ?? ""]), ""),
        ...ifChain("shortTitle", bookIds.map((id) => [id, shortTitle(id)]), ""),
    ];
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
        "export fun exampleBrowserReason(id: String): String? {",
        ...examples.map((example) => [example, browserReason(example)]).filter(([, reason]) => reason)
            .map(([example, reason]) => `    if (id == ${literal(example.id)}) { return ${literal(reason)}; }`),
        "    return null;",
        "}",
        "export fun exampleStdin(id: String): String {",
        ...examples.filter((example) => typeof example.meta.stdin === "string").map((example) => `    if (id == ${literal(example.id)}) { return ${literal(example.meta.stdin)}; }`),
        '    return "";',
        "}",
        "export fun exampleReason(id: String): String? {",
        ...examples.filter((example) => example.meta.reason).map((example) => `    if (id == ${literal(example.id)}) { return ${literal(example.meta.reason)}; }`),
        "    return null;",
        "}",
        ...extra,
        "",
    ];
    return lines.join("\n");
}

// Markup trims text as JSX does: a line break and the blanks around it vanish, and two lines of text are joined by one
// space. So "named\n<code>x</code>" reads "namedx". Returns the lines (1-based) where running text meets an inline
// element across a line break.
const inline = "code|strong|em|b|i|a|kbd|Term|Xref|Diag";
const pageTemplate = fs.readFileSync(path.join(site, "shell", "page.html"), "utf8");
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
// The lock pins the packages the shell imports (frogengine.ribbit, for <CodeBlock>); the folder .frog/ holds them
// when frog installs into the project.
if (fs.existsSync(path.join(site, "frog.lock"))) fs.copyFileSync(path.join(site, "frog.lock"), path.join(stage, "frog.lock"));
if (fs.existsSync(path.join(site, ".frog"))) fs.cpSync(path.join(site, ".frog"), path.join(stage, ".frog"), { recursive: true });
for (const name of fs.readdirSync(path.join(site, "shell"))) {
    if (fs.statSync(path.join(site, "shell", name)).isFile() && name !== "page.html") fs.copyFileSync(path.join(site, "shell", name), path.join(stage, "shell", name));
}
for (const id of wanted) {
    const page = byId.get(id);
    if (!page) {
        problems.push(`${id}: not in coverage/pages.tsv`);
        continue;
    }
    const source = fs.readFileSync(path.join(content, id + ".fletx"), "utf8");
    // <Example id="…"/>, and the example a component takes as an attribute (<Cover example="…">).
    const exampleIds = [...source.matchAll(/(?:<Example\s+id|\sexample)="([^"]+)"/g)].map((match) => match[1]);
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
    fs.writeFileSync(path.join(stage, "shell", "gen", "current.flet"), moduleFor(page, examples, linked, [...diags].filter((code) => diagPages.has(code)), source));
    const pagesDir = path.join(stage, "pages");
    fs.rmSync(pagesDir, { recursive: true, force: true });
    fs.mkdirSync(path.join(pagesDir, path.dirname(id)), { recursive: true });
    fs.writeFileSync(path.join(pagesDir, id + ".fletx"), withHeadingIds(source));
    // The page's own HTML (shell/page.html): its title, its language, and the two style sheets, fonts.css (what MOSS
    // cannot say) and docs.css (the site's MOSS), linked from the language's root folder.
    const toRoot = "../".repeat(id.split("/").length - 1);
    const title = id === "index" ? "Froglet: the language and its book" : `${page.title} · Froglet`;
    const fill = { lang, title: escapeHtml(title), description: escapeHtml(page.title), root: toRoot, script: path.basename(id) + ".fletx" };
    fs.writeFileSync(path.join(pagesDir, id + ".html"), pageTemplate.replace(/\{(\w+)\}/g, (all, key) => fill[key] ?? all));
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
// The fonts and their licences, beside the pages of every language.
fs.mkdirSync(path.join(out, lang, "fonts"), { recursive: true });
for (const name of fs.readdirSync(path.join(site, "shell", "fonts"))) {
    fs.copyFileSync(path.join(site, "shell", "fonts", name), path.join(out, lang, "fonts", name));
}
// The page script that answers "Run" (shell/web/), and the runner it loads.
for (const name of fs.readdirSync(path.join(site, "shell", "web"))) {
    fs.copyFileSync(path.join(site, "shell", "web", name), path.join(out, lang, name));
}
if (runner) {
    const target = path.join(out, lang, "runner");
    fs.mkdirSync(target, { recursive: true });
    for (const name of fs.readdirSync(runner).filter((name) => /^froglet-.*\.js$/.test(name))) {
        fs.copyFileSync(path.join(runner, name), path.join(target, name));
    }
    fs.cpSync(path.join(runner, "_framework"), path.join(target, "_framework"), { recursive: true });
}
try { fs.rmdirSync(path.join(site, ".stage")); } catch { /* another build is still using it */ }
fs.mkdirSync(out, { recursive: true });
fs.writeFileSync(path.join(out, "coderun-examples.json"), JSON.stringify({ version: 1, examples: manifest }, null, 2));
// llms.txt at the root of the site: the one command an AI agent needs first (tools/for-ai-agents).
if (fs.existsSync(path.join(site, "llms.txt"))) fs.copyFileSync(path.join(site, "llms.txt"), path.join(out, "llms.txt"));
if (problems.length > 0) {
    console.error(problems.join("\n\n"));
    process.exit(1);
}
console.log(`${wanted.length} pages, ${manifest.length} examples${check ? " run" : ""}`);
