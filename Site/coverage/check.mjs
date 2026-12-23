// The coverage files of the site, checked against each other and against the pages:
//
//   node Site/coverage/check.mjs                 everything; exit code 1 when a file is wrong
//   node Site/coverage/check.mjs --write         the same, then writes covers.tsv again
//   node Site/coverage/check.mjs web/state ...   what a page must cover, for whoever writes it
//
// It needs Node, and Git for one check only (a row that waits on a branch already merged). README.md says what each file
// holds. Tests/Froglet.Tests/SiteCoverageTests.cs makes checks 1 to 4 of README.md too, with .NET.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const site = path.resolve(here, "..");
const content = path.join(site, "content", "en");
const args = process.argv.slice(2);
const write = args.includes("--write");
const asked = args.filter((arg) => !arg.startsWith("--"));

const problems = [];
const problem = (file, text) => problems.push(`${file}: ${text}`);
const read = (name) => fs.readFileSync(path.join(here, name), "utf8");
// A table: its first line names the columns, and each line has as many cells.
const table = (name) => {
    const [head, ...lines] = read(name).split(/\r?\n/).filter((line) => line.trim());
    const columns = head.split("\t");
    return lines.map((line) => {
        const cells = line.split("\t");
        if (cells.length !== columns.length) problem(name, `${cells.length} cells instead of ${columns.length}: ${line}`);
        return Object.fromEntries(columns.map((column, at) => [column, cells[at] ?? ""]));
    });
};
const jsonLines = (name) => read(name).split(/\r?\n/).filter((line) => line.trim()).map((line) => JSON.parse(line));
const words = (text) => text.split(/[\s,]+/).filter(Boolean);
const twice = (list) => [...new Set(list.filter((item, at) => list.indexOf(item) !== at))];

const pages = table("pages.tsv");
const byId = new Map(pages.map((page) => [page.page, page]));
const entries = table("entries.tsv");
const parts = table("parts.tsv");
const redirects = table("redirects.tsv");
const pending = read("pending.txt").split(/\r?\n/).map((line) => line.trim()).filter((line) => line && !line.startsWith("#"));
const features = jsonLines("features.jsonl");
const elsewhere = jsonLines("elsewhere.jsonl");
const source = (id) => path.join(content, id + ".fletx");
const written = new Map(pages.filter((page) => fs.existsSync(source(page.page)))
    .map((page) => [page.page, fs.readFileSync(source(page.page), "utf8")]));

// The part of a page: the longest match among the ids and folders of entries.tsv.
const partOf = (id) => {
    let found = null, length = 0;
    for (const entry of entries) for (const match of words(entry.pages)) {
        if ((match.endsWith("/") ? id.startsWith(match) : id === match) && match.length > length) [found, length] = [entry, match.length];
    }
    return found;
};
// The rows a page declares: its "// covers:" lines.
const declared = (id) => new Set([...(written.get(id) ?? "").matchAll(/^\s*\/\/\s*covers:(.*)$/gm)].flatMap((match) => words(match[1])));
const homes = new Map(pages.map((page) => [page.page, []]));
const mentions = new Map(pages.map((page) => [page.page, []]));
for (const row of features) {
    homes.get(row.page)?.push(row);
    for (const page of row.also ?? []) mentions.get(page)?.push(row);
}

if (asked.length > 0) {
    for (const id of asked) brief(id);
    process.exit(); // 1 when brief() did not find the page
}

// 1. pages.tsv and entries.tsv: each page once, in one part, its group in one piece.
const levels = ["beginner", "intermediate", "advanced", "reference", "internals", "all"];
for (const id of twice(pages.map((page) => page.page))) problem("pages.tsv", `${id} is there twice`);
for (const page of pages) {
    if (!levels.includes(page.level)) problem("pages.tsv", `${page.page}: unknown level '${page.level}'`);
    if (!page.title.trim()) problem("pages.tsv", `${page.page}: no title`);
    if (!partOf(page.page)) problem("entries.tsv", `${page.page} is in no part`);
}
const runs = [];
for (const page of pages) {
    const key = `${partOf(page.page)?.part ?? "?"} / ${page.group}`;
    if (runs.at(-1) !== key) runs.push(key);
}
for (const key of twice(runs)) problem("pages.tsv", `the pages of "${key}" are not together`);
for (const entry of entries) {
    const own = pages.filter((page) => partOf(page.page) === entry);
    if (own.length === 0) problem("entries.tsv", `${entry.part} has no page`);
    if (own.some((page) => page.group) && own.some((page) => !page.group)) problem("pages.tsv", `${entry.part}: some pages have a group, others none`);
}
// 2. parts.tsv: the chapters of the Book, in the order of pages.tsv, under the title of their part.
const chapters = parts.flatMap((part) => words(part.chapters).map((chapter) => ({ id: chapter.split("@")[0], title: part.title })));
const book = pages.filter((page) => /^book\/\d/.test(page.page));
if (chapters.map((chapter) => chapter.id).join() !== book.map((page) => page.page).join()) problem("parts.tsv", "its chapters are not those of pages.tsv, in the same order");
for (const chapter of chapters) if (byId.get(chapter.id)?.group !== chapter.title) problem("parts.tsv", `${chapter.id}: "${chapter.title}" here, "${byId.get(chapter.id)?.group}" in pages.tsv`);
// 3. pending.txt: the pages that are not written, and no other.
for (const page of pages) {
    if (!written.has(page.page) && !pending.includes(page.page)) problem("pending.txt", `${page.page} is not written and not listed`);
    if (written.has(page.page) && pending.includes(page.page)) problem("pending.txt", `${page.page} is written: remove it`);
}
for (const id of pending) if (!byId.has(id)) problem("pending.txt", `${id} is not in pages.tsv`);
// 4. redirects.tsv: from a page that is gone to one that is there, and no link left behind.
for (const { from, to } of redirects) {
    if (byId.has(from)) problem("redirects.tsv", `${from} is still a page`);
    if (!byId.has(to) && !/^https:\/\//.test(to)) problem("redirects.tsv", `${from} leads to ${to}, which is no page`);
    for (const [id, text] of written) if (text.includes(`"${from}"`)) problem(`${id}.fletx`, `links to ${from}, which was dropped: use ${to}`);
}
// 5. features.jsonl and elsewhere.jsonl.
const statuses = ["main", "branch", "partial", "planned", "superseded", "removed"];
const known = new Set(features.map((row) => row.id));
for (const id of twice([...features, ...elsewhere].map((row) => row.id))) problem("features.jsonl", `${id} is there twice`);
for (const row of features) {
    if (!byId.has(row.page)) problem("features.jsonl", `${row.id}: its page ${row.page || "(none)"} is not in pages.tsv`);
    for (const page of row.also ?? []) if (!byId.has(page)) problem("features.jsonl", `${row.id}: also ${page}, which is not in pages.tsv`);
    if (!statuses.includes(row.status.split(":")[0])) problem("features.jsonl", `${row.id}: unknown status '${row.status}'`);
    if (!row.title || !row.doc || !(row.sources?.length > 0)) problem("features.jsonl", `${row.id}: a title, a doc and a source are needed`);
}
for (const row of elsewhere) if (!row.to || !row.why) problem("elsewhere.jsonl", `${row.id}: say where it went and why`);
const git = (...rest) => spawnSync("git", ["-C", site, ...rest], { encoding: "utf8" });
for (const branch of new Set(features.filter((row) => row.status.startsWith("branch:")).map((row) => row.status.slice("branch:".length)))) {
    const name = [`origin/${branch}`, branch].find((ref) => git("rev-parse", "-q", "--verify", `${ref}^{commit}`).status === 0);
    if (name && git("merge-base", "--is-ancestor", name, "HEAD").status === 0) {
        problem("features.jsonl", `${branch} is merged: change the status of ${features.filter((row) => row.status === `branch:${branch}`).map((row) => row.id).join(", ")}`);
    }
}
// 6. The pages: the rows they declare exist. What they do not declare yet is counted, not refused: a row that is new, or
//    that changed its page, waits for the next time its page is written.
const owed = [];
for (const id of written.keys()) {
    const own = declared(id);
    for (const row of own) if (!known.has(row)) problem(`${id}.fletx`, `covers ${row}, which is not in features.jsonl`);
    const missing = homes.get(id).filter((row) => !own.has(row.id)).map((row) => row.id);
    if (missing.length > 0) owed.push({ id, missing });
}
// 7. glossary.tsv: a word once, in alphabetical order, and defined when a page uses it.
const glossary = table("glossary.tsv");
const defined = new Set(glossary.map((entry) => entry.id));
for (const id of twice(glossary.map((entry) => entry.id))) problem("glossary.tsv", `${id} is there twice`);
for (const entry of glossary) if (!/^[a-z0-9][a-z0-9-]*$/.test(entry.id) || !/\.$/.test(entry.definition)) problem("glossary.tsv", `${entry.id}: an id in small letters, and a definition that ends with a full stop`);
for (const [id, text] of written) for (const [, term] of text.matchAll(/<Term\s+id="([^"]+)"/g)) if (!defined.has(term)) problem(`${id}.fletx`, `<Term id="${term}"> has no line in glossary.tsv`);
// 8. covers.tsv: each page and its rows, written by --write.
const covers = ["page\trows\talso", ...pages.map(({ page }) => [page, homes.get(page).map((row) => row.id).join(" ") || "-", mentions.get(page).map((row) => row.id).join(" ") || "-"].join("\t"))].join("\n") + "\n";
const coversFile = path.join(here, "covers.tsv");
if (write) fs.writeFileSync(coversFile, covers);
else if (!fs.existsSync(coversFile) || fs.readFileSync(coversFile, "utf8").replace(/\r\n/g, "\n") !== covers) problem("covers.tsv", "is out of date: node Site/coverage/check.mjs --write");

const count = (list) => list.reduce((sum, item) => sum + item.missing.length, 0);
const alone = pages.filter(({ page }) => homes.get(page).length === 0);
const nothing = alone.filter(({ page }) => mentions.get(page).length === 0).map(({ page }) => page);
console.log(`${pages.length} pages: ${written.size} written, ${pending.length} to write, ${redirects.length} dropped`);
console.log(`${features.length} rows on a page, ${elsewhere.length} whose subject left the site (elsewhere.jsonl)`);
console.log(`${pages.length - alone.length} pages are the home of a row; ${alone.length - nothing.length} only mention some; ${nothing.length} have none: ${nothing.join(", ") || "-"}`);
console.log(`${count(owed)} rows that ${owed.length} written pages do not declare yet${args.includes("--owed") ? ":\n" + owed.map(({ id, missing }) => `  ${id}: ${missing.join(" ")}`).join("\n") : " (--owed lists them)"}`);
console.log(`${glossary.length} words in the glossary`);
if (problems.length > 0) {
    console.error(problems.join("\n"));
    process.exitCode = 1;
}

// What somebody who writes a page needs from these files.
function brief(id) {
    const page = byId.get(id);
    if (!page) {
        const redirect = redirects.find((line) => line.from === id);
        console.error(redirect ? `${id} was dropped: ${redirect.to} (${redirect.why})` : `${id} is not in pages.tsv`);
        process.exitCode = 1;
        return;
    }
    const part = partOf(id);
    const own = declared(id);
    console.log(`${id} · ${page.title}\n${part.entry} / ${part.title}${page.group ? ` / ${page.group}` : ""} · level ${page.level} · ${written.has(id) ? "written" : "to write"}`);
    const links = [...written].filter(([other, text]) => other !== id && text.includes(`"${id}"`)).map(([other]) => other);
    console.log(`Linked from ${links.length} pages${links.length ? ": " + links.join(", ") : ""}`);
    console.log(`\n// covers: ${homes.get(id).map((row) => row.id).join(" ")}\n`);
    for (const row of homes.get(id)) {
        console.log(`${row.id}${written.has(id) && !own.has(row.id) ? " (not declared yet)" : ""}\n  ${row.title}\n  status: ${row.status}\n  ${row.doc}`);
        if (row.example) console.log(`  example: ${row.example}`);
        console.log(`  sources: ${row.sources.join("; ")}`);
        if (row.also?.length) console.log(`  also on: ${row.also.join(", ")}`);
        console.log("");
    }
    if (mentions.get(id).length) console.log(`Rows whose home is another page, to mention and link:\n${mentions.get(id).map((row) => `  ${row.id} (${row.page}): ${row.title}`).join("\n")}`);
}
