// Generates the diagnostics index (content/en/reference/diagnostics/*.fletx) from the compiler's own catalogue:
//
//   node Site/tools/diagnostics.mjs --frog <frog of main> [--branch-frog <frog of a branch> --branch <name>]
//
// `frog explain --json` lists every code the compiler, the runtime and the backends report, with its family, stage,
// reason, help, and for the common ones a program that reports it and the same program fixed. Those pairs become
// examples (examples/reference/diagnostics/<code>/wrong and fixed); their expected output is what `frog run` prints
// now, and the site's build checks it again each time. A code that only the branch's frog knows is marked upcoming.
// Codes reported outside `frog explain` are listed in coverage/diagnostics-extra.jsonl (same fields).
// The hand-written pages (reading, web, workbench, docs, mods) are left alone. Never edit a generated page: change
// the catalogue (Froglet.Packages/FrogDiagnosticCatalog.cs) or the extra file, and run this again.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const args = process.argv.slice(2);
const option = (name) => {
    const at = args.indexOf(name);
    return at < 0 ? undefined : args[at + 1];
};
const frog = option("--frog") ?? "frog";
const branchFrog = option("--branch-frog");
const branch = option("--branch") ?? "a branch";

const explain = (exe) => {
    const run = spawnSync(exe, ["explain", "--json"], { encoding: "utf8", maxBuffer: 64 << 20 });
    if (run.status !== 0) throw new Error(`${exe} explain --json failed: ${run.stderr}`);
    return JSON.parse(run.stdout);
};
const main = explain(frog);
const mainCodes = new Set(main.map((entry) => entry.code));
const entries = [...main];
const extraFile = path.join(site, "coverage", "diagnostics-extra.jsonl");
if (fs.existsSync(extraFile)) {
    for (const line of fs.readFileSync(extraFile, "utf8").split(/\r?\n/).filter((line) => line.trim())) {
        const entry = JSON.parse(line);
        mainCodes.add(entry.code);
        entries.push(entry);
    }
}
if (branchFrog) {
    // A code the branch gives a meaning that main already reports (explained or not) is a collision: both are shown,
    // the branch's under its own anchor, until one of them is renumbered.
    for (const entry of explain(branchFrog)) {
        if (main.some((known) => known.code === entry.code)) continue;
        entries.push({ ...entry, upcoming: branch, clash: mainCodes.has(entry.code) });
    }
}
// What the compiler says for each code, from its source (--source <checkout of main>, --branch-source <checkout of the
// branch>): the message strings written beside the code where it is reported, an interpolated part shown as "…".
// Most codes share their family's explanation in `frog explain`; these messages are what tells them apart.
function messagesIn(root) {
    const found = new Map();
    if (!root) return found;
    const walk = (folder) => {
        for (const item of fs.readdirSync(folder, { withFileTypes: true })) {
            const full = path.join(folder, item.name);
            if (item.isDirectory()) {
                if (!/^(bin|obj|Tests|node_modules|\.git|Site|ThirdParty)$/.test(item.name)) walk(full);
            } else if (item.name.endsWith(".cs") && !/Tests?\.cs$/.test(item.name) && !item.name.includes("DiagnosticCatalog")) {
                const text = fs.readFileSync(full, "utf8");
                for (const match of text.matchAll(/"((?:FLET|FLETC|FLETIL|FLETJS|FLW)\d{3,4})"/g)) {
                    const window = text.slice(match.index + match[0].length, match.index + match[0].length + 700).split(/;\s*\n/)[0];
                    const literals = [...window.matchAll(/(\$?)"((?:[^"\\\n]|\\.)*)"(\s*\+\s*)?/g)];
                    const messages = [];
                    let current = "";
                    for (const literal of literals) {
                        let value = literal[2].replace(/\\"/g, '"').replace(/\\n/g, " ").replace(/\\\\/g, "\\");
                        if (literal[1] === "$") value = value.replace(/\{\{/g, "\u0001").replace(/\}\}/g, "\u0002").replace(/\{[^{}]*\}/g, "…").replace(/\u0001/g, "{").replace(/\u0002/g, "}");
                        current += value;
                        if (!literal[3]) {
                            // A string inside an interpolation splits a literal in two: drop such pieces.
                            const piece = current.trim();
                            if (piece.length > 12 && piece.includes(" ") && !/^(FLET|FLW)/.test(piece) && !/[{}]/.test(piece) && !/^[,;:)\]]/.test(piece)) messages.push(piece);
                            current = "";
                        }
                    }
                    if (messages.length === 0) continue;
                    if (!found.has(match[1])) found.set(match[1], new Set());
                    for (const message of messages) found.get(match[1]).add(message);
                }
            }
        }
    };
    walk(root);
    return found;
}
const mainMessages = messagesIn(option("--source"));
const branchMessages = messagesIn(option("--branch-source"));
const messagesOf = (entry) => [...((entry.upcoming ? branchMessages : mainMessages).get(entry.code) ?? [])].slice(0, 8);

const anchor = (entry) => entry.clash ? `${entry.code}-${entry.upcoming.replace(/[^A-Za-z0-9]+/g, "-")}` : entry.code;

// The page of a code, by prefix and number.
const pageOf = (code) => {
    if (code.startsWith("FLETIL")) return "il";
    if (code.startsWith("FLETC")) return "native";
    if (code.startsWith("FLETJS")) return "web";
    if (code.startsWith("FLW")) return "workbench";
    if (code.startsWith("FD") || code.startsWith("FROGGEN")) return "docs";
    const number = Number(code.slice(4));
    const block = Math.floor(number / 100);
    if (block <= 11) return "lexical";
    const byBlock = { 12: "names-types", 13: "modules", 14: "declarations", 15: "project", 16: "control", 17: "classes", 18: "generics", 19: "markup" };
    if (byBlock[block]) return byBlock[block];
    if (block >= 20 && block <= 33) return "runtime";
    if (block >= 40 && block <= 42) return "platforms";
    if (block >= 60 && block <= 69) return "mods";
    return "packages";
};
const handWritten = new Set(["reading"]);

// What a family page says before its codes, where the codes alone do not tell the whole story.
const intros = {
    web: [
        "frog build --target web turns Froglet into plain JavaScript, with no plug-in and no WebAssembly. It compiles Int, Float, String, Bool, null, List, Map, records, enums, top-level functions, lambdas and closures (which capture by reference) and every loop. What it cannot represent in JavaScript is refused when the program is built, with one of the codes below, so a page never fails later for that reason: try/catch, classes and structs, async functions, list slices and the collections other than List and Map (FLETJS002), the sized numbers (FLETJS003), the host functions that have no JavaScript implementation (FLETJS001), the members it does not implement (FLETJS007), and the exports a page cannot call (FLETJS008).",
        "These codes are not in frog explain yet: their text here comes from the web target's contract.",
    ],
    workbench: [
        "The language workbench reads a language declared in a .fgram file, parses the files written in that language, and lowers them to Froglet. Its diagnostics point into the file being read, like the compiler's, and are reported when the file is lowered.",
    ],
    docs: [
        "A package's documentation (its docs/ folder and frogdoc.json, the frogdoc/1 format) is checked when the package is published. An FD code refuses the package; an FDW code is a warning, and the package is accepted. FD009, FD011 and FD012 do not exist.",
        "FROGGEN codes come from the C# source generator that turns a C# class marked as a Froglet native module into the code Froglet calls: they are reported by the C# compiler, when the C# project builds.",
    ],
    mods: [
        "A game can load mods: bytecode files (.fletbc) and signed archives (.fletmod) that frog build --mod writes. The game checks each one before it runs anything of it, and refuses it with one of these codes.",
    ],
};

const pages = new Map(fs.readFileSync(path.join(site, "coverage", "pages.tsv"), "utf8").split(/\r?\n/).slice(1)
    .filter((line) => line.trim()).map((line) => line.split("\t")).map(([id, , title]) => [id, title]));
const homes = new Map();
for (const line of fs.readFileSync(path.join(site, "coverage", "features.jsonl"), "utf8").split(/\r?\n/).filter((l) => l.trim())) {
    const feature = JSON.parse(line);
    if (!homes.has(feature.page)) homes.set(feature.page, []);
    homes.get(feature.page).push(feature.id);
}

const literal = (text) => '{"' + text.replace(/\r\n?/g, "\n").replace(/\\/g, "\\\\").replace(/"/g, '\\"')
    .replace(/\$/g, "\\$").replace(/\n/g, "\\n").replace(/\t/g, "\\t") + '"}';

// Writes an example folder from a program; returns its id, or null when the program does not do what it should.
const examplesRoot = path.join(site, "examples", "reference", "diagnostics");
function example(code, name, source, wantCode) {
    const id = `reference/diagnostics/${code.toLowerCase()}/${name}`;
    const folder = path.join(examplesRoot, code.toLowerCase(), name);
    fs.rmSync(folder, { recursive: true, force: true });
    fs.mkdirSync(folder, { recursive: true });
    // A program of several files marks each with a line "// file: <name>" (the catalogue's convention).
    const parts = source.split(/^\/\/ file: *(\S+) *\r?\n/m);
    if (parts.length > 1) {
        for (let at = 1; at < parts.length; at += 2) {
            fs.mkdirSync(path.dirname(path.join(folder, parts[at])), { recursive: true });
            fs.writeFileSync(path.join(folder, parts[at]), parts[at + 1]);
        }
    } else {
        fs.writeFileSync(path.join(folder, "main.flet"), source);
    }
    const tiers = code.startsWith("FLETIL") ? ["il"] : code.startsWith("FLETC") ? ["native"] : ["vm"];
    // The VM runs under the code runner's default budget, so a program that loops for ever ends with FLET5001.
    const flags = tiers[0] === "il" ? ["--il"] : tiers[0] === "native" ? ["--native"] : ["--max-instructions", "10000000"];
    const run = spawnSync(frog, ["run", ...flags, "main.flet"], { cwd: folder, encoding: "utf8", input: "", timeout: 60_000 });
    const said = `${run.stdout}${run.stderr}`.replace(/\r\n?/g, "\n");
    const meta = { id };
    if (tiers[0] !== "vm") meta.tiers = tiers;
    if (wantCode) {
        if (run.status === 0 || !said.includes(code)) {
            meta.run = false;
            meta.reason = `frog run${tiers[0] === "vm" ? "" : " --" + tiers[0]} does not report ${code} for this program alone: it is reported in a project or by another tool`;
            fs.writeFileSync(path.join(folder, "expected.txt"), "");
        } else {
            meta.expectCodes = [code];
            meta.expectExit = run.status;
            fs.writeFileSync(path.join(folder, "expected.txt"), said.replace(/\s+$/, "") + "\n");
        }
    } else {
        if (run.status !== 0) {
            meta.run = false;
            meta.reason = `the fixed program does not run alone with frog run (exit ${run.status})`;
            fs.writeFileSync(path.join(folder, "expected.txt"), "");
        } else {
            fs.writeFileSync(path.join(folder, "expected.txt"), run.stdout.replace(/\r\n?/g, "\n"));
        }
    }
    fs.writeFileSync(path.join(folder, "example.json"), JSON.stringify(meta, null, 2) + "\n");
    return id;
}

const byPage = new Map();
for (const entry of entries.sort((a, b) => a.code.localeCompare(b.code, "en", { numeric: true }))) {
    const page = pageOf(entry.code);
    if (!byPage.has(page)) byPage.set(page, []);
    byPage.get(page).push(entry);
}
const out = path.join(site, "content", "en", "reference", "diagnostics");
fs.mkdirSync(out, { recursive: true });
// Only the generated examples, one folder per code: a hand-written page keeps its own beside them.
if (fs.existsSync(examplesRoot)) {
    for (const name of fs.readdirSync(examplesRoot).filter((name) => /^(flet|flw|fd|froggen)/.test(name))) {
        fs.rmSync(path.join(examplesRoot, name), { recursive: true, force: true });
    }
}
let exampleCount = 0;
const written = [];
for (const [page, list] of [...byPage].sort()) {
    if (handWritten.has(page)) continue;
    const id = `reference/diagnostics/${page}`;
    const covers = homes.get(id) ?? [];
    const lines = [
        "// Generated by Site/tools/diagnostics.mjs from `frog explain --json`: do not edit, run it again.",
        ...(covers.length ? [`// covers: ${covers.join(" ")}`] : ["// covers:"]),
        "include std.dom;",
        "import site.{Page, Example, Upcoming, Xref};",
        "",
        "export fun App(): Node {",
        `    return <Page needs={["reference/diagnostics/reading"]}>`,
        "        <p>",
        "            Every code of this page, as the compiler explains it (<code>frog explain CODE</code> prints the same",
        "            text). <Xref page=\"reference/diagnostics/reading\">Reading a diagnostic</Xref> says how a diagnostic is",
        "            laid out; <Xref page=\"reference/diagnostics/index\">the index</Xref> lists every code.",
        "        </p>",
        ...(intros[page] ?? []).map((paragraph) => `        <p>${literal(paragraph)}</p>`),
    ];
    // Codes grouped by family, the families in the order of their first code.
    const families = [...new Set(list.map((entry) => entry.family))];
    let family = null;
    for (const entry of families.flatMap((name) => list.filter((item) => item.family === name))) {
        if (entry.family !== family) {
            family = entry.family;
            lines.push(`        <h2>${literal(family)}</h2>`);
        }
        lines.push(`        <section id="${anchor(entry)}">`);
        lines.push(`            <h3><code>${entry.code}</code></h3>`);
        if (entry.upcoming) {
            lines.push(entry.clash
                ? `            <Upcoming branch="${entry.upcoming}">That branch gives this code a second meaning, beside the one main already reports (above): one of the two will be renumbered.</Upcoming>`
                : `            <Upcoming branch="${entry.upcoming}">This code comes with that branch.</Upcoming>`);
        }
        lines.push(`            <p>${literal(`${entry.stage === "runtime" ? "Reported while the program runs. " : "Reported when the program is compiled. "}${entry.reason}`)}</p>`);
        if (entry.help) lines.push(`            <p><strong>Fix.</strong> ${literal(entry.help)}</p>`);
        const messages = messagesOf(entry);
        if (messages.length > 0) {
            lines.push(`            <p>${messages.length === 1 ? "The message:" : "The messages it comes with:"}</p>`);
            lines.push("            <ul>");
            for (const message of messages) lines.push(`                <li><code>${literal(message)}</code></li>`);
            lines.push("            </ul>");
        }
        if (entry.failing && !entry.upcoming) {
            lines.push(`            <p>A program that reports it:</p>`);
            lines.push(`            <Example id="${example(entry.code, "wrong", entry.failing, true)}"/>`);
            exampleCount++;
            if (entry.fixed) {
                lines.push(`            <p>The same program, fixed:</p>`);
                lines.push(`            <Example id="${example(entry.code, "fixed", entry.fixed, false)}"/>`);
                exampleCount++;
            }
        }
        lines.push("        </section>");
    }
    lines.push("    </Page>;", "}", "");
    fs.writeFileSync(path.join(out, `${page}.fletx`), lines.join("\n"));
    written.push(id);
}

// The index: every code, its family and its page.
const index = [
    "// Generated by Site/tools/diagnostics.mjs from `frog explain --json`: do not edit, run it again.",
    `// covers: ${(homes.get("reference/diagnostics/index") ?? []).join(" ")}`,
    "include std.dom;",
    "import site.{Page, Xref, href};",
    "",
    "export fun App(): Node {",
    "    return <Page>",
    "        <p>",
    "            Every diagnostic has a stable code: <code>FLET</code> and four digits for the compiler, the runtime and the",
    "            virtual machine, <code>FLETC</code> for the native C backend, <code>FLETIL</code> for the IL tier, and",
    "            the web build has <code>FLETJS</code>, the language workbench <code>FLW</code>, package",
    "            documentation <code>FD</code> and the C# source generator <code>FROGGEN</code>. The first two digits of",
    "            a <code>FLET</code> code name its family. <code>frog explain CODE</code> explains any of them in the",
    "            terminal; <Xref page=\"reference/diagnostics/reading\">Reading a diagnostic</Xref> shows how one is laid out.",
    "        </p>",
    "        <table>",
    "            <thead><tr><th>Code</th><th>Family</th><th>Stage</th></tr></thead>",
    "            <tbody>",
    ...entries.map((entry) => `                <tr><td><a href={href("reference/diagnostics/${pageOf(entry.code)}") + "#${anchor(entry)}"}>${entry.code}</a></td><td>${literal(entry.family)}${entry.upcoming ? " (upcoming)" : ""}</td><td>${entry.stage}</td></tr>`),
    "            </tbody>",
    "        </table>",
    "    </Page>;",
    "}",
    "",
];
fs.writeFileSync(path.join(out, "index.fletx"), index.join("\n"));
written.push("reference/diagnostics/index");
console.log(`${entries.length} codes, ${written.length} pages, ${exampleCount} examples`);
console.log(written.join(" "));
