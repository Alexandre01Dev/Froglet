// Proves what comparison.json says of itself, and looks in the pages for the phrases that jamais.json forbids.
//
//   node Site/data/check.mjs                      the data: its shape, its counts, its programs, the rules' own examples
//   node Site/data/check.mjs --lists <folder>     and each sentence, word for word, in the lists it comes from
//   node Site/data/check.mjs --pages              the forbidden phrases, page by page (--why: the reasons; --look: also
//                                                 the phrases a person has to judge)
//   node Site/data/check.mjs --run <frog>         the Froglet side of the programs, run again: which ones answer
//                                                 otherwise (it needs what `frog doctor` asks for)
//
// It ends with exit code 1 when something is wrong. The build can import `forbidden` for the pages it writes.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const read = (file) => fs.readFileSync(path.join(here, file), "utf8");
export const comparison = JSON.parse(read("comparison.json"));
export const rules = JSON.parse(read("jamais.json")).rules.map((rule) => ({
    ...rule,
    any: new RegExp([rule.pattern, rule.fr].filter(Boolean).join("|"), "giu"),
    allowed: rule.unless ? new RegExp(rule.unless, "iu") : null,
}));

// ---- What the three lists of 2026-12-22 hold: the counts, then the entries of each language (annex B of the plan).

const listed = { ahead: 50, shared: 15, equal: 20, behind: 114, unmeasured: 36 };
const letters = { F: "ahead", S: "shared", E: "equal", R: "behind", U: "unmeasured" };
const entriesOf = {
    rust: "F1 F21 S3 S4 E4 R1 R2 R4 R7 R9 R15 R16 R21 R27 R28 R29 R32 R33 U1 U3",
    zig: "F1 F3 F6 F14 F20 S2 E2 E4 R1 R5 R15 R18 R22 R30 R32 R33 U2 U4 U8",
    go: "F1 F2 F15 F19 S1 S5 E4 R1 R3 R8 R10 R15 R17 R23 R29 R32 R33 U1 U4 U8",
    c: "F1 F4 F7 F10 F16 S3 E5 R1 R11 R15 R19 R24 R29 R32 R33 U1 U3 U8",
    cpp: "F1 F4 F8 F11 S3 S6 E5 R1 R12 R15 R19 R24 R29 R32 R33 U2 U3 U8",
    odin: "F1 F9 F12 F17 F20 E3 E4 R1 R13 R15 R25 R30 R32 R33 U2 U4 U6 U7 U8",
    nim: "F5 F13 F18 S7 E1 E2 E4 R1 R6 R14 R15 R20 R26 R31 R32 R33 U2 U4 U8",
    python: "F1 F6 F11 F12 E1 E2 R1 R2 R5 R11 R14 R16 R18 R19 R20 R23 R24 U2",
    javascript: "F2 F4 F12 E2 R1 R2 R3 R4 R5 R8 R10 R11 R14 R16 R17 R18 R19 R21 R23 R24 U7",
    mojo: "F5 F8 F10 S1 S3 E2 R1 R14 R16 R18 R23 R24 U1 U3 U4 U8",
    gleam: "E1 E2 R1 R5 R6 R9 R11 R12 R15 R16 R18 R19 R23 R24 U1 U3 U8",
    roc: "F9 E1 E2 R1 R7 R11 R13 R14 R16 R17 R18 R23 R24 U1 U3 U5 U8",
    v: "F5 F7 S2 S4 E2 R1 R11 R12 R14 R16 R18 R23 R24 U1 U3 U6 U8",
    elixir: "F3 E1 E2 R1 R5 R9 R11 R12 R15 R16 R18 R19 R22 R23 R24 U1 U3 U8",
    swift: "F3 S1 E3 E5 R1 R2 R3 R5 R8 R11 R13 R14 R15 R17 R18 R22 R23 U1 U2 U4",
    kotlin: "F1 F6 E3 E4 E5 R1 R2 R6 R8 R9 R10 R11 R13 R14 R15 R17 R18 R22 R23 U1 U2 U4",
    csharp: "F1 F4 F6 F9 E3 E4 E5 R1 R2 R8 R10 R11 R13 R14 R15 R17 R18 R21 R22 R23 U1 U2 U4",
    java: "F1 F5 F6 F7 F8 F9 S2 E5 R1 R2 R8 R10 R11 R13 R14 R15 R17 R18 R22 R23 U1 U2 U4",
    dart: "F1 F8 S3 E5 R1 R2 R4 R7 R8 R13 R14 R15 R17 R18 R19 R22 R23 U1 U2 U4",
    typescript: "F2 F8 S2 E1 E2 E5 R1 R2 R8 R10 R12 R13 R14 R15 R16 R17 R18 R20 R21 R22 R23 U1 U3 U4",
};
const files = { applications: "affirmations-applications.md", systems: "affirmations-systems.md", scripting: "affirmations-scripting-new.md" };

const flat = (text) => text.replace(/\s+/g, " ").trim();
const count = (rows, field) => rows.reduce((all, row) => ({ ...all, [row[field]]: (all[row[field]] ?? 0) + 1 }), {});

/// Annex B of the plan, when it is in the folder of the lists: [["rust", "F1 F21 S3 ..."], ...].
function annexB(folder) {
    const plan = path.join(folder, "plan.md");
    if (!fs.existsSync(plan)) return [];
    const text = fs.readFileSync(plan, "utf8");
    const ids = new Map(comparison.languages.map((one) => [one.name, one.id]));
    return text.slice(text.indexOf("## Annex B.")).split("\n").map((line) => line.split("|").map((cell) => cell.trim())).filter((cells) => ids.has(cells[1])).map((cells) => {
        const entries = cells.slice(3, 8).filter((cell) => cell !== "none").flatMap((cell) => cell.slice(2).split(", ").flatMap((one) => {
            const [first, last = first] = one.split("–").map(Number);
            return Array.from({ length: last - first + 1 }, (_, i) => cell[0] + (first + i));
        }));
        return [ids.get(cells[1]), entries.join(" ")];
    });
}

// ---- The data.

export function checkData(listsFolder) {
    const wrong = [];
    const say = (ok, message) => { if (!ok) wrong.push(message); };
    const { rows, limits, languages, topics, verdicts } = comparison;
    const known = new Set(languages.map((one) => one.id));
    const verdictIds = verdicts.map((one) => one.id);
    say(new Set(rows.map((row) => row.id)).size === rows.length, "two rows have the same id");
    for (const row of rows) {
        const at = `${row.id}: `;
        say(/^[a-z]+-[A-Za-z0-9-]+$/.test(row.id), at + "an id is a list, a dash and a name");
        say(verdictIds.includes(row.verdict), at + `unknown verdict ${row.verdict}`);
        say(topics.some((one) => one.id === row.topic), at + `unknown topic ${row.topic}`);
        for (const language of [...row.languages, ...(row.alsoFor ?? [])]) say(known.has(language), at + `unknown language ${language}`);
        for (const language of Object.keys(row.sayEach ?? {})) say(row.languages.includes(language), at + `a sentence for ${language}, which is not in the row`);
        say(row.say || (row.verdict === "unmeasured" && row.note), at + "no sentence, and no note that says why");
        for (const limit of row.limits) say(limit[0] !== "@" || limits[limit.slice(1)], at + `unknown limit ${limit}`);
        say(row.verdict !== "ahead" || row.limits.length > 0, at + "a row that puts Froglet ahead names its limit");
        say(/^\d{4}-\d\d-\d\d$/.test(row.date), at + "no date");
        const { froglet, rival } = row.evidence;
        const ran = froglet?.ran ? (rival?.ran ? "both" : "froglet") : rival?.ran ? "rival" : "neither";
        say(row.ran === ran, at + `ran says ${row.ran}, the evidence ${ran}`);
        say(row.verdict !== "ahead" || rival?.ran || rival?.links?.length, at + "ahead, with neither a run nor a page of the other language");
        for (const link of rival?.links ?? []) {
            say(/^https:\/\//.test(link.url), at + `not an address: ${link.url}`);
            for (const language of link.for ?? []) say(row.languages.includes(language), at + `a page for ${language}, which is not in the row`);
        }
        say(row.list === "site" ? !row.listed : verdictIds.includes(row.listed), at + "listed: the verdict of the list, for a row that comes from one");
        if (row.listed && row.listed !== row.verdict) say(row.change?.why && row.change?.proof, at + "the verdict changed without its proof");
        if (row.correction) say(row.correction.say && row.correction.why, at + "a correction needs its sentence and its reason");
        if (row.programs) {
            const folder = path.join(here, "programs", row.programs.folder);
            for (const file of [row.programs.froglet, row.programs.rival].flat().filter(Boolean)) say(fs.existsSync(path.join(folder, file)), at + `no program ${row.programs.folder}/${file}`);
        }
    }
    // Nothing private, and no note of the working folder, in a file that ships.
    const all = JSON.stringify(comparison) + read("jamais.json");
    for (const word of ["/Users/", "/home/", "/private/", ".work/", ".local", "192.168.", "10.0.0."]) say(!all.includes(word), `a private address in the data: ${word}`);

    // The counts of the lists, then the entries of each language.
    const old = rows.filter((row) => row.listed);
    const counts = count(old, "listed");
    for (const verdict of verdictIds) say(counts[verdict] === listed[verdict], `${verdict}: ${counts[verdict]} rows of the lists, ${listed[verdict]} expected`);
    say(Object.keys(entriesOf).length === languages.length, "a language is missing from the table of entries");
    for (const [language, entries] of Object.entries(entriesOf)) {
        const got = new Set(old.filter((row) => row.languages.includes(language)).map((row) => row.entry));
        const want = entries.split(" ");
        const differs = [...want.filter((one) => !got.has(one)).map((one) => `lacks ${one}`), ...[...got].filter((one) => !want.includes(one)).map((one) => `has ${one}`)];
        say(differs.length === 0, `${language}: ${differs.join(", ")}`);
        for (const row of old) if (row.languages.includes(language)) say(letters[row.entry[0]] === row.listed, `${row.id}: entry ${row.entry}, listed ${row.listed}`);
    }

    // Each sentence, word for word.
    let sentences = 0;
    if (listsFolder) {
        for (const [list, file] of Object.entries(files)) {
            const text = flat(fs.readFileSync(path.join(listsFolder, file), "utf8"));
            for (const row of old.filter((one) => one.list === list)) for (const sentence of [row.say, row.sayOne].filter(Boolean)) {
                sentences += 1;
                say(text.includes(`"${sentence}"`), `${row.id}: not word for word in ${file}: ${sentence.slice(0, 60)}...`);
            }
        }
        const annex = annexB(listsFolder);
        say(annex.length === 0 || annex.length === languages.length, `annex B of the plan: ${annex.length} languages read`);
        for (const [language, entries] of annex) say(entries === entriesOf[language], `annex B of the plan: ${language} has ${entries}`);
    }

    // The programs: each has a page that says how it was run, and what it printed.
    let programs = 0;
    const base = path.join(here, "programs");
    for (const folder of fs.existsSync(base) ? fs.readdirSync(base).sort() : []) {
        const about = path.join(base, folder, "about.json");
        if (!fs.existsSync(about)) { say(false, `programs/${folder}: no about.json`); continue; }
        const { files: ran } = JSON.parse(fs.readFileSync(about, "utf8"));
        for (const one of ran) {
            programs += 1;
            say(fs.existsSync(path.join(base, folder, one.file)), `programs/${folder}: no ${one.file}`);
            say(one.language && one.command && one.version && one.date && ["list", "again"].includes(one.from), `programs/${folder}/${one.file}: language, command, version, date and from`);
            say(typeof one.prints === "string" && !/\/(Users|private|home)\//.test(one.prints), `programs/${folder}/${one.file}: what it prints, without a private path`);
        }
    }

    // The rules: each phrase is caught, and no advice is.
    for (const rule of rules) {
        for (const phrase of rule.phrases) say(forbidden(phrase, { look: true }).some((hit) => hit.rule.id === rule.id), `jamais.json, ${rule.id}: "${phrase}" is not caught`);
        for (const hit of forbidden(rule.instead)) say(false, `jamais.json, ${rule.id}: its own advice is caught by ${hit.rule.id}`);
        say(rule.why && rule.instead && ["refuse", "look"].includes(rule.level), `jamais.json, ${rule.id}: why, instead, level`);
    }
    // What a page prints of a row is held to the rules too.
    for (const row of rows) {
        const shown = row.correction ? [row.correction.say] : [row.say, row.sayOne, ...Object.values(row.sayEach ?? {})];
        const texts = [...shown, row.note, ...row.limits.map((one) => (one[0] === "@" ? limits[one.slice(1)] : one)), row.evidence.froglet?.what, row.evidence.rival?.what].filter(Boolean);
        for (const text of texts) for (const hit of forbidden(text)) say(false, `${row.id}: "${hit.words}" (${hit.rule.id})`);
    }
    return { wrong, counts, now: count(rows, "verdict"), changed: old.filter((row) => row.listed !== row.verdict), added: rows.filter((row) => !row.listed), sentences, programs };
}

// ---- The programs, again.

/// Runs the Froglet side of each program with `frog`, in a copy, and compares what it prints with about.json:
/// [{ program, same, exit, prints }]. Lines printed before, such as a warning, do not count. A program recorded `with` a
/// change is left out: the change is told in words.
export function runAgain(frog, each = () => {}) {
    const all = [];
    const base = path.join(here, "programs");
    for (const folder of fs.readdirSync(base).sort()) {
        const { files: recorded } = JSON.parse(fs.readFileSync(path.join(base, folder, "about.json"), "utf8"));
        for (const one of recorded.filter((file) => file.language === "froglet" && !file.with)) {
            const copy = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "froglet-comparison-")));
            fs.cpSync(path.join(base, folder), copy, { recursive: true });
            const cwd = path.join(copy, path.dirname(one.file));
            const command = one.command.replace(/^frog(?= )/, () => `"${path.resolve(frog)}"`);
            const run = spawnSync("/bin/sh", ["-c", `{ ${command}; } 2>&1`], { cwd, encoding: "utf8", env: { ...process.env, NO_COLOR: "1" } });
            const prints = (run.stdout ?? "").replaceAll(cwd + "/", "").replaceAll(cwd, ".").trimEnd();
            fs.rmSync(copy, { recursive: true, force: true });
            all.push({ program: `${folder}/${one.file}`, same: prints.endsWith(one.prints) && run.status === one.exit, exit: run.status, prints });
            each(all.at(-1), one);
        }
    }
    return all;
}

// ---- The phrases.

/// The forbidden phrases of a plain text: [{ rule, words, sentence, at }].
export function forbidden(text, { look = false } = {}) {
    const hits = [];
    // A sentence ends before a capital letter: the ? of a type, in the middle of one, does not end it.
    const ends = [0, ...[...text.matchAll(/[.!?](?=\s+["“«(]*\p{Lu})|\n/gu)].map((end) => end.index + 1), text.length];
    for (const rule of rules) {
        if (rule.level === "look" && !look) continue;
        for (const match of text.matchAll(rule.any)) {
            const sentence = text.slice(ends.findLast((end) => end <= match.index), ends.find((end) => end >= match.index + match[0].length)).trim();
            if (rule.allowed?.test(sentence)) continue;
            hits.push({ rule, words: match[0], sentence, at: match.index });
        }
    }
    return hits.sort((a, b) => a.at - b.at);
}

/// The words a reader sees in a .fletx page, and for each letter its place in the file.
export function wordsOf(source) {
    let text = "";
    const at = [];
    const put = (letters, from, step = 1) => { for (let i = 0; i < letters.length; i++) { text += letters[i]; at.push(from + i * step); } };
    const inline = new Set(["a", "abbr", "b", "code", "em", "i", "kbd", "span", "strong", "sub", "sup", "Diag", "Term", "Xref"]);
    let i = Math.max(0, source.search(/export fun App/));
    while (i < source.length) {
        const c = source[i];
        if (c === "<" && /[A-Za-z/]/.test(source[i + 1] ?? "")) {
            const name = /^<\/?([A-Za-z0-9]+)/.exec(source.slice(i))?.[1] ?? "";
            let j = i + 1, quoted = false, depth = 0;
            for (; j < source.length; j++) { // the end of the tag, past the strings and the braces of its attributes
                if (quoted) { if (source[j] === "\\") j++; else if (source[j] === '"') quoted = false; continue; }
                if (source[j] === '"') quoted = true; else if (source[j] === "{") depth++; else if (source[j] === "}") depth--;
                else if (source[j] === ">" && depth === 0) break;
            }
            const tag = source.slice(i, j + 1);
            if (!inline.has(name)) put("\n", i);
            for (const shown of tag.matchAll(/\b(?:text|title|blurb|caption|label)=\{?"((?:[^"\\]|\\.)*)"/g)) {
                const start = i + shown.index + shown[0].length - shown[1].length - 1;
                put(shown[1].replace(/\\n/g, " \n").replace(/\\(.)/g, " $1"), start); // same length: the places stay right
                put("\n", j);
            }
            i = j + 1;
        } else if (c === "{") {
            const literal = /^\{"((?:[^"\\]|\\.)*)"\}/.exec(source.slice(i));
            if (literal) { put(literal[1].replace(/\\(.)/g, " $1"), i + 2); i += literal[0].length; } else i++;
        } else if (/\s/.test(c)) {
            if (!/\s$/.test(text)) put(" ", i);
            i++;
        } else { put(c, i); i++; }
    }
    return { text, at };
}

/// The forbidden phrases of a file of the site, with their lines.
export function forbiddenIn(file, options) {
    const source = fs.readFileSync(file, "utf8");
    const { text, at } = file.endsWith(".fletx") ? wordsOf(source) : { text: source, at: null };
    return forbidden(text, options).map((hit) => ({ ...hit, line: source.slice(0, at ? at[hit.at] : hit.at).split("\n").length }));
}

const pagesUnder = (folder) => fs.readdirSync(folder, { withFileTypes: true }).flatMap((one) => (one.isDirectory() ? pagesUnder(path.join(folder, one.name)) : one.name.endsWith(".fletx") ? [path.join(folder, one.name)] : []));

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
    const args = process.argv.slice(2);
    if (args.includes("--pages")) {
        const site = path.resolve(here, "..");
        const options = { look: args.includes("--look") };
        const targets = [...pagesUnder(path.join(site, "content")), path.join(site, "llms.txt")].filter((file) => fs.existsSync(file)).sort();
        let hits = 0, pages = 0;
        for (const file of targets) {
            const found = forbiddenIn(file, options);
            if (!found.length) continue;
            pages += 1;
            console.log(path.relative(site, file).replace(/^content\//, "").replace(/\.fletx$/, ""));
            for (const hit of found) {
                hits += 1;
                console.log(`  ${hit.line}: "${hit.words}" (${hit.rule.id}${hit.rule.level === "look" ? ", to judge" : ""})  ${flat(hit.sentence).slice(0, 150)}`);
                if (args.includes("--why")) console.log(`      ${hit.rule.why}\n      Say: ${hit.rule.instead}`);
            }
        }
        console.log(`${hits} phrases on ${pages} of ${targets.length} files`);
        process.exit(hits ? 1 : 0);
    }
    if (args.includes("--run")) {
        const all = runAgain(args[args.indexOf("--run") + 1], (now, before) => {
            console.log(`${now.same ? "same   " : "differs"} ${now.program}`);
            if (!now.same) console.log(`  was ${before.exit}: ${before.prints.split("\n")[0]}\n  is  ${now.exit}: ${now.prints.split("\n")[0]}`);
        });
        const differ = all.filter((one) => !one.same).length;
        console.log(`${all.length} programs run again, ${differ} answer otherwise`);
        process.exit(differ ? 1 : 0);
    }
    const at = args.indexOf("--lists");
    const { wrong, counts, now, changed, added, sentences, programs } = checkData(at >= 0 ? args[at + 1] : null);
    const show = (all) => comparison.verdicts.map((one) => `${one.id} ${all[one.id] ?? 0}`).join(", ");
    console.log(`In the lists: ${show(counts)}; ${Object.values(counts).reduce((a, b) => a + b, 0)} rows, 20 languages as in annex B.`);
    console.log(`Now:          ${show(now)}; ${changed.length} verdicts changed, ${added.length} rows added.`);
    for (const row of changed) console.log(`  ${row.id}: ${row.listed} -> ${row.verdict}. ${row.change?.why ?? ""}`);
    if (at >= 0) console.log(`${sentences} sentences are word for word in the lists.`);
    console.log(`${programs} programs, ${rules.length} rules.`);
    for (const line of wrong) console.log("wrong: " + line);
    console.log(wrong.length ? `${wrong.length} wrong` : "OK");
    process.exit(wrong.length ? 1 : 0);
}
