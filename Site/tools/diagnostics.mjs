// The error codes: one data file made from frog's sources, and the pages of reference/diagnostics/ drawn from it.
//
//   node Site/tools/diagnostics.mjs                         reads frog's sources at HEAD, writes the data and the pages
//   node Site/tools/diagnostics.mjs --at <commit>           the same, from the sources of another commit
//   node Site/tools/diagnostics.mjs --check                 writes nothing: exit code 1 when a file is out of date
//   node Site/tools/diagnostics.mjs --run <frog> [CODE …]   runs the examples of the codes, and writes what frog says of them
//
// Run the first line after each merge. It says which codes are new, gone, or said in other words, and what is missing.
//
// The codes are in three files of coverage/:
//   diagnostics-text.jsonl    by hand: why a code is reported and what to write instead. Never written here.
//   diagnostics-pages.jsonl   by hand: the pages, what they say first, their groups of codes. Never written here. A line
//                             "never" lists codes that the sources hold and that no command of frog reports: no page has them.
//   diagnostics.jsonl         all that is known of each code. Written here, like the pages: change the two others.
//
// The French pages (content/fr) come from two more files, by hand too: diagnostics-text.fr.jsonl, one line per code, and
// diagnostics-pages.fr.jsonl, one line per line of diagnostics-pages.jsonl. What frog prints stays in English. Each line says
// in "from" which English text it was made from: --check says when a French text is missing or when its English has changed.
//
// The sources are read through Git, so a checkout that holds a few folders only will do. A code counts when a source
// reports it: a test, a comment, a comparison or a hint that names it does not. Its messages are the texts written beside
// it, where "…" stands for what changes from one program to the other.
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { hash } from "./cache.mjs";
import { pageHash } from "./locales.mjs";

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const coverage = path.join(site, "coverage");
const content = path.join(site, "content", "en");
const examples = path.join(site, "examples");
/** A branch that adds codes: they are marked "not yet" until the commit that is read holds the branch. */
const next = "claude/parite-frog-33e3df";

const args = process.argv.slice(2);
const option = (name) => { const at = args.indexOf(name); return at < 0 ? undefined : args.splice(at, 2)[1]; };
const flag = (name) => { const at = args.indexOf(name); return at >= 0 && Boolean(args.splice(at, 1)); };
const commit = option("--at") ?? "HEAD";
const frogToRun = option("--run");
const checking = flag("--check");

// ---- 1. What frog's sources report

/** Who reports the codes of a file: the first line that fits decides, and a file without a line is not read. */
const reporters = [
    ["Tools/FrogCliSelfHost/src/Cli/Diagnostics.flet", ""], // the texts of `frog explain`
    ["Tools/FrogCliSelfHost/src/Cli/Explain", ""], // its catalogue, on the branch of parity
    ["Tools/FrogCliSelfHost/src/Cli/WebRuntime.flet", ""], // no source imports it
    ["Tools/FrogCliSelfHost/src/Cli/PageRuntime.flet", "page"],
    ["Tools/FrogCliSelfHost/src/Cli/DefaultHostSurface.flet", "page"], // holds the text of std.ui
    ["Tools/FrogCliSelfHost/web/", "page"],
    ["Tools/FrogCliSelfHost/src/", "frog"],
    ["Tools/FletSelfHost/", "frog"],
    ["Tools/Ccmel/src/", "frog"],
    ["Froglet/Native/", "program"],
    ["Tools/FletLlvm/runtime/", "program"],
    ["Bundled/", "program"],
    ["Packages/", "program"],
    ["Tools/FletVm/", "machine"], // the machines that no installer ships
    // The part that frog has for --target jvm, then the tool FletJvm, which nobody has. The runtime of a jar says the same as
    // that of a native program, in other words: only the file with a code of its own is read.
    ["Tools/FletJvm/runtime/dev/froglet/rt/Loop.java", "program"],
    ["Tools/FletJvm/runtime/", ""],
    ...["Full", "JavaApi", "JavaTypes", "Code", "ClassFile", "Asm"].map((name) => [`Tools/FletJvm/Jvm/${name}`, "frog"]),
    ["Tools/FletJvm/", "machine"],
    ["Tools/FletLlvm/", "machine"],
];
const isSource = (file) => /\.(flet|fletx|c|h|js|mjs|rs|java)$/.test(file) && !/(^|\/)(tests?|bench(es)?|examples)\//i.test(file);
const prefix = "(?:FLET[A-Z]*|FLINT|CCMEL|LF|FROG|FLW)";
const isCode = (text) => /^(?:(?:FLET|FROG|LF|FLETC|FLETIL|FLETJ|FLETJVM|FLETLLVM|FLETPY|FLINT|FLW)\d{4}|FLETJS\d{3}|(?:CCMEL|FLETSH|FLETVM)\d{2})$/.test(text);
/** Where a value of the program stands in a message. */
const hole = "…";

const git = (...words) => spawnSync("git", ["-C", site, ...words], { maxBuffer: 1 << 30 });
const known = (name) => git("rev-parse", "-q", "--verify", `${name}^{commit}`).status === 0;
const merged = () => git("merge-base", "--is-ancestor", next, commit).status === 0;

/** The sources of frog at a commit: [{ file, by, text }]. */
function sourcesAt(name) {
    const listed = git("ls-tree", "-r", "--full-tree", name);
    if (listed.status !== 0) throw new Error(`git ls-tree ${name}: ${listed.stderr}`);
    const list = listed.stdout.toString().split("\n").filter(Boolean).map((line) => {
        const [about, file] = line.split("\t");
        return { file, hash: about.split(" ")[2], by: reporters.find(([start]) => file.startsWith(start))?.[1] };
    }).filter(({ file, by }) => by && isSource(file));
    const all = spawnSync("git", ["-C", site, "cat-file", "--batch"], { input: list.map(({ hash }) => hash + "\n").join(""), maxBuffer: 1 << 30 }).stdout;
    let at = 0;
    for (const source of list) {
        const head = all.indexOf(10, at);
        const size = Number(all.toString("latin1", at, head).split(" ")[2]);
        source.text = all.toString("utf8", head + 1, head + 1 + size);
        at = head + size + 2;
    }
    return list;
}

/** The words of a source, comments left out: { name }, { sign } or { text } (a string, with a hole for each ${value}). */
function wordsOf(source, language) {
    const words = Object.assign([], { language });
    let at = 0;
    const string = (quote, filled) => {
        let value = "";
        for (;;) {
            const char = source[at];
            if (at >= source.length || source.startsWith(quote, at)) { at += quote.length; return value; }
            if (char === "\\") {
                const after = source[at + 1];
                value += { n: "\n", t: "\t", r: "\r", "\n": "" }[after] ?? after;
                at += 2;
            } else if (filled && char === "$" && source[at + 1] === "{") {
                at += 2;
                for (let depth = 1; depth > 0 && at < source.length;) {
                    const inner = source[at++];
                    if (inner === '"' || (language === "js" && /['`]/.test(inner))) string(inner, inner !== "'");
                    else depth += inner === "{" ? 1 : inner === "}" ? -1 : 0;
                }
                value += hole;
            } else { value += char; at++; }
        }
    };
    while (at < source.length) {
        const char = source[at], from = at;
        if (source.startsWith("//", at) || source.startsWith("/*", at)) {
            const end = char + source[at + 1] === "//" ? "\n" : "*/";
            at = source.indexOf(end, at + 2);
            at = at < 0 ? source.length : at + end.length;
        } else if (/\s/.test(char)) at++;
        else if (char === '"' || (language === "js" && /['`]/.test(char))) {
            at++;
            const value = string(char, char !== "'" && language !== "c");
            // In C the values of a message come after it: %s, %lld.
            words.push({ at: from, text: language === "c" ? value.replace(/%(?:\.\*|\.?\d+)?(?:l{0,2}|z)[sdiuxfgc]/g, hole).replaceAll("%%", "%") : value });
        } else if (char === "'" && language === "c") { at++; string("'", false); words.push({ at: from, sign: "''" }); }
        else if (/[\w$]/.test(char)) { while (/[\w$]/.test(source[at] ?? "")) at++; words.push({ at: from, name: source.slice(from, at) }); }
        else {
            at += /^[=!]==/.test(source.slice(at, at + 3)) ? 3 : /^(==|!=|&&|\|\||\?\?|\?\.|=>|<=|>=|\+=)/.test(source.slice(at, at + 2)) ? 2 : 1;
            words.push({ at: from, sign: source.slice(from, at) });
        }
    }
    return words;
}
const opens = (word) => /^[([{]$/.test(word?.sign);
const closes = (word) => /^[)\]}]$/.test(word?.sign);
const step = (word) => (opens(word) ? 1 : closes(word) ? -1 : 0);
/** The place of the bracket that closes the one at words[open]. */
function closing(words, open) {
    for (let at = open, depth = 0; at < words.length; at++) if ((depth += step(words[at])) === 0) return at;
    return words.length;
}
/** Where the expression that starts there ends: at its comma, its semicolon, or the bracket that closes what is around it. */
function endOf(words, from) {
    let at = from;
    for (let depth = 0; at < words.length; at++) {
        if (closes(words[at]) && depth === 0) break;
        depth += step(words[at]);
        if (depth === 0 && /^[,;]$/.test(words[at].sign)) break;
        // A statement of Froglet may end with its line: no expression goes on with one of these words.
        if (depth === 0 && at > from && /^(return|const|var|fun|for|while|break|continue|this)$/.test(words[at].name) && !words[at - 1].sign) break;
    }
    return at;
}
const says = (text) => text.replaceAll(hole, "").trim() !== "";

/** The texts that the expression words[from..to[ can give. What is not written there is a hole. */
function textsOf(words, from, to, deep = 0) {
    const find = (start, test) => { for (let at = start, depth = 0; at < to; at++) { depth += step(words[at]); if (depth === 0 && test(words[at])) return at; } return to; };
    // In C and in JavaScript, condition ? a : b.
    const asks = words.language === "flet" ? to : find(from, (word) => word.sign === "?");
    if (asks < to) {
        let open = 0;
        const other = find(asks, (word) => (open += word.sign === "?" ? 1 : word.sign === ":" ? -1 : 0) === 0);
        return [...textsOf(words, asks + 1, other, deep), ...textsOf(words, other + 1, to, deep)];
    }
    // In Froglet, if (condition) a else b.
    if (words[from]?.name === "if" && words[from + 1]?.sign === "(") {
        const then = closing(words, from + 1) + 1;
        const other = find(then, (word) => word.name === "else");
        return [...textsOf(words, then, other, deep), ...textsOf(words, other + 1, to, deep)];
    }
    // a + b + c, and in C the strings that follow each other.
    const parts = [];
    let start = from;
    for (let at = from, depth = 0; at < to; at++) {
        depth += step(words[at]);
        if (depth !== 0) continue;
        if (words[at].sign === "+") { parts.push([start, at]); start = at + 1; }
        else if (words.language === "c" && words[at].text !== undefined && at > start) { parts.push([start, at]); start = at; }
        if (words[start]?.name === "if" && words.language === "flet") break; // the rest of the sum belongs to its else
    }
    parts.push([start, to]);
    let texts = [""];
    for (const [a, b] of parts) {
        const [first, second, third, fourth] = words.slice(a, a + 4);
        let values = b > a ? [hole] : [""];
        if (b - a === 1 && first.text !== undefined) values = [first.text];
        else if (first?.sign === "(" && closing(words, a) === b - 1) values = textsOf(words, a + 1, b - 1, deep);
        else if (first?.name === "if") values = textsOf(words, a, b, deep);
        else if (first?.name && deep < 3) {
            const called = first.name === "this" && second?.sign === "." && fourth?.sign === "(" ? a + 3 : second?.sign === "(" ? a + 1 : -1;
            if (b - a === 1 || (b - a === 3 && second.name === "as")) values = given(words, a, deep);
            else if (called > 0 && closing(words, called) === b - 1) values = words.language === "c" ? textsOf(words, called + 1, endOf(words, called + 1), deep) : returned(words, (called === a + 3 ? third : first).name, deep);
        }
        texts = texts.flatMap((text) => values.map((value) => text + value)).slice(0, 24);
    }
    return texts;
}
/** What the variable read at words[use] was given since its declaration. In C, what snprintf wrote into it. */
function given(words, use, deep) {
    const { name } = words[use];
    let texts = [];
    const blocks = []; // read backwards, a "}" opens a block that is closed: its own variables do not count
    for (let at = use - 1; at > 0 && use - at < 1200; at--) {
        if (words[at].sign === "}") blocks.push(texts.length);
        else if (words[at].sign === "{") blocks.pop();
        if (words[at].name === "fun" && words[at + 1]?.name && blocks.length === 0) break;
        if (words[at].name !== name || words[at - 1]?.sign === ".") continue;
        const typed = words[at + 1]?.sign === ":" && words[at + 3]?.sign === "=";
        if (words[at + 1]?.sign === "=" || typed) {
            const from = at + (typed ? 4 : 2), to = endOf(words, from);
            if (words.slice(from, to).some((word) => word.name === name)) return [hole]; // a list put together piece by piece
            const declared = words[at - 1]?.sign === "?" || (words[at - 1]?.name && !/^(else|return)$/.test(words[at - 1].name));
            if (declared && blocks.length > 0) texts = texts.slice(texts.length - blocks.at(-1));
            else texts.unshift(...textsOf(words, from, to, deep + 1));
            if (declared && blocks.length === 0) break;
        } else if (words[at - 2]?.name === "snprintf" && words[at + 1]?.sign === ",") {
            const format = endOf(words, at + 2) + 1;
            texts.unshift(...textsOf(words, format, endOf(words, format), deep + 1));
            break;
        }
    }
    const said = texts.filter(says);
    return said.length > 0 ? said : passed(words, use, deep);
}
/** What the calls of the function around words[use] give for this parameter, as in fun problem(text: String) { report("FLET…", text); }. */
function passed(words, use, deep) {
    let fun = use;
    while (fun >= 0 && !(words[fun].name === "fun" && words[fun + 1]?.name)) fun--;
    const last = fun < 0 ? 0 : closing(words, fun + 2);
    let index = 0, at = fun + 3;
    for (let depth = 0; at < last && !(depth === 0 && words[at].name === words[use].name && words[at + 1]?.sign === ":"); at++) {
        depth += step(words[at]);
        if (depth === 0 && words[at].sign === ",") index++;
    }
    if (fun < 0 || at >= last || use < last) return [hole];
    const texts = [];
    words.forEach((word, call) => {
        if (word.name !== words[fun + 1].name || words[call + 1]?.sign !== "(" || words[call - 1]?.name === "fun") return;
        let from = call + 2;
        for (let n = 0; n < index; n++) from = endOf(words, from) + 1;
        texts.push(...textsOf(words, from, endOf(words, from), deep + 1));
    });
    const said = texts.filter(says);
    return said.length > 0 ? said : [hole];
}
/** The texts that a function of the same file returns. */
function returned(words, name, deep) {
    const fun = words.findIndex((word, at) => word.name === "fun" && words[at + 1]?.name === name && words[closing(words, at + 2) + 2]?.name === "String");
    if (fun < 0) return [hole];
    const body = words.findIndex((word, at) => at > closing(words, fun + 2) && word.sign === "{");
    const texts = [];
    for (let at = body, end = closing(words, body); at < end; at++) if (words[at].name === "return") texts.push(...textsOf(words, at + 1, endOf(words, at + 1), deep + 1));
    const said = [...new Set(texts)].filter(says);
    return said.length > 0 ? said : [hole];
}

/** The calls that look at a code and do not report it. */
const compares = /^(startsWith|strcmp|strncmp|contains|equals|has|indexOf|includes|attachHint|noteReceiver|tryHint\w*|ldcString)$/;
/** Each place that reports a code at a commit: [{ code, by, at, texts, help, warning }], and the sources. */
function reportsAt(name) {
    const found = [];
    const sources = sourcesAt(name);
    const constants = new Map(); // Class.name for static var name: String = "CODE"; in C, NAME for #define NAME "CODE"
    for (const { text } of sources) {
        let owner = "";
        for (const [, type, field, code, macro, value] of text.matchAll(/^(?:export |abstract )*class (\w+)|^\s*static var (\w+): String = "([A-Z]+\d+)"|^#define (\w+) "([A-Z]+\d+)"/gm)) {
            if (type) owner = type;
            else if (isCode(code ?? value)) constants.set(field ? `${owner}.${field}` : macro, code ?? value);
        }
    }
    const named = new RegExp(`\\b(?:${prefix}\\d{2,4}|${[...constants.keys()].join("|").replaceAll(".", "\\.")})\\b`);
    for (const { file, by, text: source } of sources.filter(({ text }) => named.test(text))) {
        const text = /\.rs$/.test(file) ? source.replace(/\{\w*\}/g, "$${}") : source; // the holes of Rust, as those of Froglet
        const words = wordsOf(text, /js$/.test(file) ? "js" : /\.([ch]|java)$/.test(file) ? "c" : "flet");
        const lineOf = (at) => { let line = 1; for (let from = text.indexOf("\n"); from >= 0 && from < at; from = text.indexOf("\n", from + 1)) line++; return line; };
        look(words, by, (word) => `${file}:${lineOf(word.at)}`);
        function look(words, by, place) {
            words.forEach((word, at) => {
                if (word.text !== undefined && !isCode(word.text)) {
                    // A line that is printed whole, or a program inside a string: the runtime of a page, std.ui.
                    const printed = new RegExp(`^(?:frog: |froglet: |error:? |warning )?(${prefix}\\d{2,4}):? `).exec(word.text);
                    if (printed && isCode(printed[1])) found.push({ code: printed[1], by, at: place(word), warning: /^warning/.test(word.text), texts: textsOf(words, at, endOf(words, at)).map((said) => said.slice(said.indexOf(printed[1]) + printed[1].length).replace(/^:? /, "")) });
                    else if (new RegExp(`["'\`]${prefix}\\d{2,4}["'\`]`).test(word.text)) look(wordsOf(word.text.replace(/\\r\t/g, "\n"), file.endsWith("PageRuntime.flet") ? "js" : "flet"), by === "frog" ? "program" : by, () => place(word));
                    return;
                }
                const dotted = words[at - 1]?.sign === "." && words[at - 2]?.name;
                const code = word.text ?? constants.get(dotted ? `${dotted}.${word.name}` : word.name);
                if (code === undefined || [words[at - 1]?.name, words[at - 2]?.name].includes("define") || words[at - 6]?.name === "static") return;
                const before = words[at - (dotted ? 3 : 1)]?.sign, after = words[at + 1]?.sign;
                const tested = (sign) => /^([=!]==?|=>)$/.test(sign) || (words.language !== "c" && sign === ":");
                if (tested(before) || tested(after)) return;
                // The call around it: back to the bracket that is open there.
                let open = at - 1;
                for (let depth = 0; open >= 0 && !(opens(words[open]) && depth === 0) && !(depth === 0 && words[open].sign === ";"); open--) depth -= step(words[open]);
                const call = words[open]?.sign === "(" ? words[open - 1]?.name ?? "" : "";
                if (compares.test(call)) return;
                const report = { code, by, at: place(word), texts: [], help: [], warning: /warning/i.test(call) };
                if (words[open]?.sign === "(") {
                    // The arguments after the code: the first that is a text is the message, the next one the help.
                    for (let from = at + 2, last = closing(words, open); after === "," && from < last;) {
                        const to = endOf(words, from);
                        const said = textsOf(words, from, to).filter((one) => one.replaceAll(hole, "").trim().length > 2);
                        if (said.length > 0 && report.texts.length === 0) report.texts = said;
                        else if (said.length > 0 && report.help.length === 0) report.help = said;
                        from = to + 1;
                    }
                } else if (before === "=" && after === ";") {
                    // In C: status->code = "…"; status->message = "…";
                    const told = words.findIndex((other, n) => n > at && n < at + 12 && other.name === "message");
                    if (told > 0) report.texts = textsOf(words, told + 2, endOf(words, told + 2));
                }
                found.push(report);
            });
        }
    }
    return { reports: found, sources };
}

// ---- 2. The data: what the sources say, and what was written by hand

const jsonLines = (name) => (fs.existsSync(path.join(coverage, name)) ? fs.readFileSync(path.join(coverage, name), "utf8").split(/\r?\n/).filter((line) => line.trim()).map((line) => JSON.parse(line)) : []);
const byNumber = (a, b) => a.localeCompare(b, "en", { numeric: true });
const unique = (list) => [...new Set(list)];
const written = new Map(jsonLines("diagnostics-text.jsonl").map((row) => [row.code, row]));
const plan = jsonLines("diagnostics-pages.jsonl");
const before = new Map(jsonLines("diagnostics.jsonl").map((row) => [row.code, row]));
const titles = new Map(fs.readFileSync(path.join(coverage, "pages.tsv"), "utf8").split(/\r?\n/).slice(1).filter((line) => line.trim()).map((line) => line.split("\t")).map(([id, , title]) => [id, title]));
const missing = [];

/** Where a code goes while nobody has given it a group: the page of its number. */
function pageByNumber(code) {
    const [, letters, digits] = /^([A-Z]+)(\d+)$/.exec(code);
    const pages = { LF: "moss", FLINT: "flint", FROG: "flint", FLW: "workbench", FLETC: "native", CCMEL: "native", FLETSH: "native", FLETJS: "web", FLET: { 10: "lexical", 11: "lexical", 12: "names-types", 13: "modules", 14: "declarations", 15: "project", 16: "control", 17: "classes", 18: "generics", 19: "markup", 40: "platforms", 41: "platforms", 42: "platforms", 50: "packages", 60: "engines", 90: "packages" }[digits.slice(0, 2)] ?? "runtime" };
    return pages[letters] ?? "engines";
}

/** The pages that lead to a code, and those that show it in a program. */
const naming = new Map();
const showing = new Map();
for (const file of fs.readdirSync(content, { recursive: true }).filter((name) => name.endsWith(".fletx"))) {
    const id = file.slice(0, -6).replaceAll(path.sep, "/");
    if (id.startsWith("reference/diagnostics/")) continue;
    const source = fs.readFileSync(path.join(content, file), "utf8");
    for (const [, code] of source.matchAll(/(?:<Diag\s+code=|\bdiag\()"([A-Z]+\d+)"/g)) naming.set(code, unique([...(naming.get(code) ?? []), id]));
    for (const [, example] of source.matchAll(/<Example\s+id="([^"]+)"/g)) {
        const about = path.join(examples, ...example.split("/"), "example.json");
        for (const code of (fs.existsSync(about) && JSON.parse(fs.readFileSync(about, "utf8")).expectCodes) || []) showing.set(code, unique([...(showing.get(code) ?? []), id]));
    }
}
const shelves = ["reference/", "ffi/", "std/", "tools/", "web/", "shaders/", "book/", "notes/"];
const shelf = (id) => (shelves.findIndex((start) => id.startsWith(start)) + shelves.length + 1) % (shelves.length + 1);
/** Where the rule behind a code is explained: two pages at most, those that show it in a program if there are any, the reference first. */
const pagesOf = (code) => (showing.get(code) ?? naming.get(code) ?? []).toSorted((a, b) => shelf(a) - shelf(b) || a.localeCompare(b)).slice(0, 2);

/** The examples of a code: its own folder, a program that is wrong then the same one repaired, or that of another page. */
function examplesOf(code) {
    const own = `reference/diagnostics/${code.toLowerCase()}`;
    const folder = path.join(examples, own);
    const names = fs.existsSync(folder) ? fs.readdirSync(folder).filter((name) => fs.existsSync(path.join(folder, name, "example.json"))) : [];
    if (names.length > 0) return names.sort((a, b) => /^fixed/.test(a) - /^fixed/.test(b) || a.localeCompare(b)).map((name) => `${own}/${name}`);
    const lent = written.get(code)?.example;
    if (lent && !fs.existsSync(path.join(examples, lent, "example.json"))) missing.push(`${code}: its example ${lent} does not exist`);
    return lent ? [lent] : [];
}

/** Another tool than frog: its codes are written by hand, message included. */
const isOther = (by) => !reporters.some(([, name]) => name === by);
/** Without the spaces and the signs that put a message together, to look a text up in the sources. */
const squash = (text) => text.replace(/\\(["'\\$])/g, "$1").replace(/"\s*\+?\s*"/g, "").replace(/\s+/g, "");
/** The pieces of the messages written by hand that no source holds. "printed" marks those copied from a run. */
function unsaid(sources) {
    const squashed = sources.map(({ text }) => squash(text)).join("\n");
    return [...written.values()].filter(({ by, printed }) => !printed && !by?.some(isOther)).flatMap(({ code, messages }) => (messages ?? []).flatMap((message) => message.split(/…|'|\. /)).map((piece) => piece.replace(/^[\s.,:;)]+|[\s.,:;(]+$/g, ""))
        .filter((piece) => piece.length > 4 && !squashed.includes(squash(piece))).map((piece) => `${code}: the sources do not say "${piece}"`));
}

/**
 * What the sources report, and what the next branch adds: { now, later, unsaid }. Reading them takes a few seconds, more on
 * a busy machine, so it is kept in .cache/ until a source of frog, a message written by hand or this reader changes.
 */
function readSources() {
    const folders = unique(reporters.map(([start]) => start.split("/")).map((names) => (names[0] === "Tools" || names[0] === "Froglet" ? names.slice(0, 2) : names.slice(0, 1)).join("/")));
    const trees = (name) => folders.map((folder) => git("rev-parse", "-q", "--verify", `${name}:${folder}`).stdout.toString().trim());
    const script = fs.readFileSync(fileURLToPath(import.meta.url), "utf8");
    const key = createHash("sha256").update(JSON.stringify([trees(commit), known(next) && !merged() && trees(next), script.slice(script.indexOf("// ---- 1."), script.indexOf("// ---- 2.")), [...written.values()].map(({ messages }) => messages)])).digest("hex");
    const kept = path.join(site, ".cache", "diagnostics.json");
    const last = fs.existsSync(kept) ? JSON.parse(fs.readFileSync(kept, "utf8")) : {};
    if (last.key === key) return last;
    const now = reportsAt(commit), later = known(next) ? (merged() ? { reports: [], sources: [] } : reportsAt(next)) : null;
    const read = { key, now: now.reports, later: later?.reports ?? null, unsaid: unsaid([...now.sources, ...(later?.sources ?? [])]) };
    fs.mkdirSync(path.dirname(kept), { recursive: true });
    fs.writeFileSync(kept, JSON.stringify(read));
    return read;
}

function makeData() {
    // The branch may be out of reach, in another clone: then its codes are those that the last run knew.
    const { now, later, unsaid } = readSources();
    missing.push(...unsaid);
    const group = (reports) => { const codes = new Map(); for (const report of reports) codes.set(report.code, [...(codes.get(report.code) ?? []), report]); return codes; };
    const today = group(now);
    const waiting = later ? group(later.filter(({ by }) => by !== "machine")) : new Map([...before.values()].filter((row) => row.state === "next").map((row) => [row.code, null]));
    const places = new Map();
    for (const row of plan) for (const code of row.codes ?? []) {
        if (places.has(code)) missing.push(`${code} is in two groups of diagnostics-pages.jsonl`);
        places.set(code, row);
    }
    const rows = [];
    for (const code of unique([...today.keys(), ...waiting.keys(), ...places.keys()]).sort(byNumber)) {
        const hand = written.get(code) ?? {};
        const place = places.get(code);
        if (place?.never) continue;
        const found = today.get(code) ?? waiting.get(code);
        const state = today.has(code) ? "today" : waiting.has(code) ? "next" : hand.by?.some(isOther) ? "elsewhere" : "none";
        if (found === null) { rows.push(before.get(code)); continue; }
        if (state === "none") { missing.push(`${code} is in a group of ${place.page}, and nothing reports it`); continue; }
        if (!place) missing.push(`${code} has no group in diagnostics-pages.jsonl: it stands at the end of its page`);
        const page = `reference/diagnostics/${place?.page ?? pageByNumber(code)}`;
        const reports = found ?? [];
        // A machine that nobody has says the same things with other words: its texts count only for its own codes.
        const readers = reports.filter((report) => report.by !== "machine");
        const counted = readers.length > 0 ? readers : reports;
        const messages = hand.messages ?? unique(counted.flatMap(({ texts }) => texts).map((text) => text.trim().replace(/…{2,}/g, hole).replace(/([.!?])…$/, "$1")).filter(says));
        const why = hand.why ?? place?.why, fix = hand.fix ?? place?.fix;
        if (messages.length === 0 && !hand.says) missing.push(`${code}: no message found in the sources: write "messages" in diagnostics-text.jsonl`);
        if (!why && !place?.table) missing.push(`${code}: nothing says why it is reported nor what to write instead`);
        rows.push({
            code, state, page, anchor: code, group: place?.group ?? "Not sorted yet",
            by: hand.by ?? unique(counted.map(({ by }) => by)),
            severity: hand.severity ?? (reports.length > 0 && reports.every(({ warning }) => warning) ? "warning" : "error"),
            messages, ...(hand.says ? { says: hand.says } : {}), ...(place?.table ? { help: hand.messages ? [] : unique(counted.flatMap(({ help }) => help)) } : {}), why, fix,
            examples: examplesOf(code), see: hand.see ?? pagesOf(code), sources: unique(counted.map(({ at }) => at)),
        });
    }
    for (const code of written.keys()) if (!rows.some((row) => row.code === code)) missing.push(`${code} has a line in diagnostics-text.jsonl, and nothing reports it any more`);
    return { rows, later: later !== null };
}

// ---- 3. The pages

/** A text as a hole of markup, {"…"}: markup changes nothing in it. */
const literal = (text) => text === "" ? "" : `{"${text.replace(/\\/g, "\\\\").replace(/"/g, '\\"').replace(/\$/g, "\\$").replace(/\n/g, "\\n").replace(/\t/g, "\\t")}"}`;
const xref = (page, text) => `<Xref page="${page}">${literal(text)}</Xref>`;
/** A sentence written by hand: `code`, [words](page/id), and a code that leads to its place. */
const inline = (text, rows, own = "") => text.split(/(`[^`]+`|\[[^\]]+\]\([a-z][\w/-]+\)|\b(?:FLET|FLETC|FLETJS|FLETSH|CCMEL|FLINT|LF)\d{2,4}\b)/).filter(Boolean).map((part) => {
    if (/^`.+`$/.test(part)) return `<code>${literal(part.slice(1, -1))}</code>`;
    const link = /^\[(.+)\]\((.+)\)$/.exec(part);
    if (link) return xref(link[2], link[1]);
    if (isCode(part)) return part !== own && rows.some((row) => row.code === part) ? `<Diag code="${part}"/>` : `<code>${part}</code>`;
    return literal(part);
}).join("");
const code = (text) => `<code>${literal(text)}</code>`;

// The words that a page puts around what frog says, in each language.
const phrases = {
    en: {
        written: "// Written by Site/tools/diagnostics.mjs. Change coverage/diagnostics-text.jsonl or diagnostics-pages.jsonl, never this page.",
        "not reported yet": "not reported yet", warning: "warning", both: "error or warning", compiling: "compiling", running: "running", "in a web page": "in a web page",
        says: (what) => `The message is ${what}.`, moreMessages: (n) => `${n} more messages with this code`, andMore: (n) => `and ${n} more`,
        fix: "Fix.", see: "See ", code: "Code", whatItSays: "What it says", whatToDo: "What to do", message: "Message", foundWhen: "Found when", unsorted: "Not sorted yet",
    },
    fr: {
        written: "// Written by Site/tools/diagnostics.mjs. Change coverage/diagnostics-text.fr.jsonl or diagnostics-pages.fr.jsonl, never this page.",
        "not reported yet": "pas encore signalé", warning: "avertissement", both: "erreur ou avertissement", compiling: "à la compilation", running: "à l’exécution", "in a web page": "dans une page web",
        says: (what) => `Le message est ${what}.`, moreMessages: (n) => `Autres messages avec ce code : ${n}`, andMore: (n) => `et ${n} de plus`,
        fix: "Que faire.", see: "Voir ", code: "Code", whatItSays: "Ce qu’il dit", whatToDo: "Que faire", message: "Message", foundWhen: "Quand", unsorted: "Pas encore classés",
    },
};
/** The language of the pages being drawn, its words, and the titles of its pages. */
let language = "en", say = phrases.en, named = titles;

/** What a code is besides an error found when compiling, which most of them are. */
const state = (row) => [row.state === "next" ? "not reported yet" : "", ["warning", "both"].includes(row.severity) ? row.severity : ""].filter(Boolean);
const when = (row) => [row.by.includes("frog") ? "compiling" : "", row.by.includes("program") ? "running" : "", row.by.includes("page") && !row.by.includes("program") ? "in a web page" : ""].filter(Boolean);
const spoken = (list) => list.map((word) => say[word]).join(", ");
const marks = (row) => spoken([...state(row), ...(when(row).join() === "compiling" ? [] : when(row))]);

function drawEntry(row, rows) {
    const mark = marks(row);
    const lines = [`<section id="${row.anchor}">`, `    <h3>${code(row.code)}${mark ? ` <small>${literal(mark)}</small>` : ""}</h3>`];
    const list = (messages) => messages.map((message) => `<li>${code(message)}</li>`).join("");
    if (row.says) lines.push(`    <p>${literal(say.says(row.says))}</p>`);
    if (row.messages.length === 1) lines.push(`    <p>${code(row.messages[0])}</p>`);
    else if (row.messages.length > 1) lines.push(`    <ul>${list(row.messages.slice(0, 4))}</ul>`);
    if (row.messages.length > 4) lines.push(`    <details><summary>${literal(say.moreMessages(row.messages.length - 4))}</summary><ul>${list(row.messages.slice(4))}</ul></details>`);
    if (row.why) lines.push(`    <p>${inline(row.why, rows, row.code)}</p>`);
    if (row.fix) lines.push(`    <p><strong>${literal(say.fix)}</strong>${literal(" ")}${inline(row.fix, rows, row.code)}</p>`);
    for (const id of row.examples) lines.push(`    <Example id="${id}"/>`);
    if (row.see.length > 0) lines.push(`    <p>${literal(say.see)}${row.see.map((page) => xref(page, named.get(page) ?? page)).join(literal(", "))}${literal(".")}</p>`);
    lines.push("</section>");
    return lines;
}

/** A group whose codes need no entry each: the codes, their messages, and frog's own help when it has one. */
function drawTable(list, rows) {
    const helped = list.some((row) => row.help?.length > 0 || row.fix);
    const cell = (texts, make) => texts.slice(0, 4).map((text) => `<div>${make(text)}</div>`).join("") + (texts.length > 4 ? `<div>${literal(say.andMore(texts.length - 4))}</div>` : "");
    return [
        `<table>`, `    <thead><tr><th>${say.code}</th><th>${say.whatItSays}</th>${helped ? `<th>${say.whatToDo}</th>` : ""}</tr></thead>`, "    <tbody>",
        ...list.map((row) => `        <tr id="${row.anchor}"><td>${code(row.code)}</td><td>${cell(row.messages, code)}</td>${helped ? `<td>${row.fix && !row.help?.length ? inline(row.fix, rows, row.code) : cell(row.help ?? [], (text) => inline(text, []))}</td>` : ""}</tr>`),
        "    </tbody>", "</table>",
    ];
}

const page = (id, imports, body) => [
    say.written,
    `// covers:${homes.get(id) ?? ""}`,
    "include std.dom;",
    `import site.{${imports.filter((name) => body.some((line) => line.includes(`<${name} `) || line.includes(`${name}(`))).concat("Page").sort().join(", ")}};`,
    "",
    "export fun App(): Node {",
    `    return <Page${id.endsWith("/index") ? "" : ' needs={["reference/diagnostics/reading"]}'}>`,
    ...body.map((line) => "        " + line),
    "    </Page>;", "}", "",
].join("\n");
const homes = new Map();
for (const row of jsonLines("features.jsonl")) homes.set(row.page, `${homes.get(row.page) ?? ""} ${row.id}`);

function drawPages(rows, plan) {
    const drawn = new Map();
    const pages = unique(plan.filter((row) => row.page).map((row) => row.page));
    for (const name of pages.filter((name) => name !== "index")) {
        const id = `reference/diagnostics/${name}`;
        const own = rows.filter((row) => row.page === id);
        const body = plan.filter((row) => row.page === name && row.intro).flatMap((row) => row.intro).map((text) => `<p>${inline(text, rows)}</p>`);
        for (const { group, text, table, codes } of [...plan.filter((row) => row.page === name && row.group), { group: "Not sorted yet" }]) {
            const title = plan.find((row) => row.page === name && row.group === group)?.title ?? (group === "Not sorted yet" ? say.unsorted : group);
            const list = own.filter((row) => row.group === group && (codes?.includes(row.code) ?? true));
            if (list.length === 0) continue;
            body.push(`<h2>${literal(title)}</h2>`);
            for (const paragraph of [text ?? []].flat()) body.push(`<p>${inline(paragraph, rows)}</p>`);
            body.push(...(table ? drawTable(list, rows) : list.flatMap((row) => drawEntry(row, rows))));
        }
        drawn.set(id, page(id, ["Diag", "Example", "Xref"], body));
    }
    drawn.set("reference/diagnostics/index", drawIndex(rows, pages, plan));
    return drawn;
}

function drawIndex(rows, pages, plan) {
    const id = "reference/diagnostics/index";
    const body = plan.filter((row) => row.page === "index" && row.intro).flatMap((row) => row.intro).map((text) => `<p>${inline(text, rows)}</p>`);
    const link = (page, anchor) => `<a href={href("${page}") + "#${anchor}"}><code>${anchor}</code></a>`;
    const start = (text) => (text.length > 130 ? text.slice(0, 130).replace(/\s\S*$/, "") + " …" : text);
    for (const name of pages.filter((name) => name !== "index")) {
        const own = rows.filter((row) => row.page === `reference/diagnostics/${name}`);
        if (own.length === 0) continue;
        body.push(`<h2>${literal(named.get(own[0].page) ?? name)}</h2>`, `<table>`, `    <thead><tr><th>${say.code}</th><th>${say.message}</th><th>${say.foundWhen}</th></tr></thead>`, "    <tbody>");
        for (const row of own) body.push(`        <tr><td>${link(row.page, row.anchor)}</td><td>${row.messages.length > 0 ? code(start(row.messages[0])) : row.says ? `<em>${literal(row.says)}</em>` : ""}</td><td>${literal(spoken([...when(row), ...state(row)]))}</td></tr>`);
        body.push("    </tbody>", "</table>");
    }
    for (const row of plan.filter((row) => row.page === "index" && row.plain)) {
        body.push(`<h2>${literal(row.plain)}</h2>`, ...[row.text ?? []].flat().map((text) => `<p>${inline(text, rows)}</p>`), "<table>", `    <thead><tr><th>${say.message}</th><th>${say.whatToDo}</th></tr></thead>`, "    <tbody>",
            ...row.lines.map(([message, fix]) => `        <tr><td>${code(message)}</td><td>${inline(fix, rows)}</td></tr>`), "    </tbody>", "</table>");
    }
    return page(id, ["Diag", "Xref", "href"], body);
}

// ---- The French: the same pages, with the texts written by hand in French

/** Which English text a French line was made from. */
const madeFrom = (...english) => hash(JSON.stringify(english)).slice(0, 8);
/** The French line for an English one, when there is one: it is said when there is none, or when the English has changed since. */
function french(line, from, about) {
    if (!line) missing.push(`${about}: no French text`);
    else if (line.from !== from) missing.push(`${about}: the English has changed since its French text ("from" should be ${from} once it is read again)`);
    return line;
}
function frenchRows(rows) {
    const lines = new Map(jsonLines("diagnostics-text.fr.jsonl").map((row) => [row.code, row]));
    for (const code of lines.keys()) if (!rows.some((row) => row.code === code && (row.why || row.fix || row.says))) missing.push(`${code} has a line in diagnostics-text.fr.jsonl, and no English text`);
    return rows.map((row) => {
        if (!row.why && !row.fix && !row.says) return row;
        const { why, fix, says } = french(lines.get(row.code), madeFrom(row.why ?? "", row.fix ?? "", row.says ?? ""), row.code) ?? {};
        return { ...row, ...(why ? { why } : {}), ...(fix ? { fix } : {}), ...(says ? { says } : {}) };
    });
}
/** The key of a line of the plan: its page, and its group, its title or nothing for the introduction. */
const keyOf = (row) => [row.page, row.group ?? row.plain ?? "intro"].join(" / ");
function frenchPlan() {
    const lines = new Map(jsonLines("diagnostics-pages.fr.jsonl").map((row) => [keyOf(row), row]));
    return plan.map((row) => {
        if (!row.intro && !row.group && !row.plain) return row;
        const fr = french(lines.get(keyOf(row)), madeFrom(row.intro ?? "", row.group ?? "", row.plain ?? "", row.text ?? "", row.lines ?? ""), keyOf(row)) ?? {};
        return {
            ...row,
            ...(fr.intro ? { intro: fr.intro } : {}), ...(fr.title ? row.plain ? { plain: fr.title } : { title: fr.title } : {}),
            ...(fr.text ? { text: fr.text } : {}), ...(fr.fixes ? { lines: row.lines.map(([message, fix], at) => [message, fr.fixes[at] ?? fix]) } : {}),
        };
    });
}
function drawFrench(rows, english) {
    const titlesIn = JSON.parse(fs.readFileSync(path.join(site, "locales", "fr.json"), "utf8"));
    language = "fr";
    say = phrases.fr;
    named = new Map([...titles].map(([id, title]) => [id, titlesIn[`page/${id}`] ?? title]));
    const drawn = drawPages(frenchRows(rows), frenchPlan());
    for (const [id, text] of drawn) drawn.set(id, `// from: ${pageHash(english.get(id))}\n${text}`);
    return drawn;
}

// ---- 4. Running the examples of the codes

/** What frog says in a copy of the folder, without what depends on the machine: the path of the files, the reminder of the rules. */
function runIn(frog, id, words) {
    const folder = fs.mkdtempSync(path.join(fs.realpathSync(os.tmpdir()), "codes-"));
    fs.cpSync(path.join(examples, id), folder, { recursive: true, filter: (file) => !/(example\.json|expected\.txt)$/.test(file) });
    const run = spawnSync(frog, [...words, "main.flet"], { cwd: folder, encoding: "utf8", input: "", timeout: 300_000, env: { ...process.env, NO_COLOR: "1" } });
    fs.rmSync(folder, { recursive: true, force: true });
    const clean = (text) => (text ?? "").replace(/\r\n?/g, "\n").replaceAll(folder + path.sep, "").replace(/^help: Froglet's rules in one page.*\n?/gm, "").trimEnd();
    return { status: run.status, out: clean(run.stdout), said: [clean(run.stdout), clean(run.stderr)].filter(Boolean).join("\n") };
}
function runExamples(rows) {
    const frog = path.resolve(frogToRun);
    let ran = 0;
    const wrong = [];
    for (const row of rows.filter((row) => row.examples?.length > 0 && (args.length === 0 || args.includes(row.code)))) {
        for (const id of row.examples) {
            const own = id.startsWith("reference/diagnostics/");
            const about = path.join(examples, id, "example.json");
            const meta = JSON.parse(fs.readFileSync(about, "utf8"));
            const fixed = /\/fixed[^/]*$/.test(id);
            const compiling = !fixed && row.by.includes("frog") && meta.expectExit !== 2;
            if (!own && !compiling) continue; // the build's --check runs it
            const warning = row.severity === "warning" || meta.run === false;
            const { status, out, said } = runIn(frog, id, compiling ? ["check", "--no-fix", ...(warning ? ["--warnings"] : [])] : ["run"]);
            ran++;
            if (fixed ? status !== 0 : !said.includes(row.code)) wrong.push(`${id}: ${fixed ? `exit code ${status}` : `${row.code} is not reported`}\n${said}`);
            else if (own && !checking) {
                fs.writeFileSync(path.join(examples, id, "expected.txt"), (fixed ? out : said) + "\n");
                const kept = Object.fromEntries(Object.entries(meta).filter(([key]) => !/^(expectCodes|expectExit|run|reason)$/.test(key)));
                if (!fixed) Object.assign(kept, warning ? { run: false, reason: "A warning: the program runs all the same, and only frog check --warnings and an editor show it." } : { expectCodes: [row.code], expectExit: status });
                fs.writeFileSync(about, JSON.stringify(kept, null, 2) + "\n");
            }
        }
    }
    console.log(`${ran} examples run, ${wrong.length} that do not do what they should${wrong.length ? ":\n" + wrong.join("\n") : ""}`);
    if (wrong.length > 0) process.exitCode = 1;
}

// ---- 5. What was done

const { rows, later } = makeData();
if (frogToRun) runExamples(rows);
const files = new Map([[path.join(coverage, "diagnostics.jsonl"), rows.map((row) => JSON.stringify(row)).join("\n") + "\n"]]);
const englishPages = drawPages(rows, plan);
for (const [id, text] of englishPages) files.set(path.join(content, id + ".fletx"), text);
for (const [id, text] of drawFrench(rows, englishPages)) files.set(path.join(site, "content", language, id + ".fletx"), text);
const stale = [...files].filter(([file, text]) => !fs.existsSync(file) || fs.readFileSync(file, "utf8").replace(/\r\n/g, "\n") !== text).map(([file]) => file);
if (!checking) for (const file of stale) { fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, files.get(file)); }

const count = (state) => rows.filter((row) => row.state === state).length;
const machines = rows.filter((row) => row.state === "today" && row.by.every((by) => by === "machine")).length;
const about = (name) => git("rev-parse", "--short", name).stdout.toString().trim();
console.log(`${count("today")} codes reported at ${about(commit)}: ${count("today") - machines} by frog, by a program or by a page, ${machines} by machines that are not shipped`);
console.log(`${count("next")} come with ${next}${later ? ` (${about(next)})` : ", which this clone does not have: as the last run knew them"}; ${count("elsewhere")} belong to other tools`);
const lost = [...naming.keys()].filter((code) => !rows.some((row) => row.code === code)).sort(byNumber);
if (lost.length > 0) console.log(`${lost.length} codes have no entry, and a page leads to them (<Diag>): the build refuses it\n${lost.map((code) => `  ${code}: ${naming.get(code).join(", ")}`).join("\n")}`);
if (before.size > 0) {
    const say = (title, list) => { if (list.length > 0) console.log(`${title}: ${list.join(" ")}`); };
    const old = (row) => before.get(row.code);
    say("New", rows.filter((row) => !old(row)).map((row) => row.code));
    say("Changed state", rows.filter((row) => old(row) && old(row).state !== row.state).map((row) => `${row.code} (${old(row).state} → ${row.state})`));
    say("Gone", [...before.keys()].filter((code) => !rows.some((row) => row.code === code)));
    say("Said in other words, read their lines again", rows.filter((row) => old(row)?.messages && row.messages && old(row).messages.join("\n") !== row.messages.join("\n")).map((row) => row.code));
}
if (missing.length > 0) console.log(`To complete:\n  ${missing.join("\n  ")}`);
console.log(stale.length === 0 ? "Every file is up to date" : `${checking ? "Out of date" : "Written"}: ${stale.map((file) => path.relative(process.cwd(), file)).join(" ")}`);
if (checking && (stale.length > 0 || missing.length > 0)) process.exitCode = 1;
