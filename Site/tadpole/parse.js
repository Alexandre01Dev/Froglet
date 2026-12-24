// The part of Froglet that the programs of the page /tadpole use, read into a tree. Every piece of the tree knows the letters
// it comes from (start, end), so a gesture on the graph can change these letters and no other. What this reader does not
// know is kept whole, as a piece named "raw": a program one types never loses a word here.
//
// Nothing in this file touches the page: Site/tools/tadpole-check.mjs runs it in Node.

const WORDS = new Set(["import", "include", "export", "enum", "record", "struct", "class", "fun", "var", "const", "if", "else", "while", "for", "in",
    "match", "return", "break", "continue", "throw", "true", "false", "null", "new", "try", "catch", "finally", "defer", "async", "await", "using"]);
const SIGNS = ["..=", "=>", "==", "!=", "<=", ">=", "&&", "||", "+=", "-=", "*=", "/=", "%=", "..", "?.", "??", "->"];
const NAME = /[\p{L}_][\p{L}\p{N}_]*/uy, NUMBER = /\d[\d_]*(?:\.\d[\d_]*)?(?:[eE][+-]?\d+)?/y;

/** The words of a text, with their place: { kind, start, end, text, line }. `line` says that a new line starts before it. */
export function cut(text) {
    const words = [];
    let at = 0, line = true;
    const push = (kind, end) => {
        words.push({ kind, start: at, end, text: text.slice(at, end), line });
        at = end;
        line = false;
    };
    const match = (shape) => { shape.lastIndex = at; return shape.exec(text)?.[0].length ?? 0; };
    while (at < text.length) {
        const letter = text[at];
        if (letter === "\n") { line = true; at++; continue; }
        if (/\s/.test(letter)) { at++; continue; }
        if (text.startsWith("//", at)) { push("comment", endOfLine(text, at)); continue; }
        if (text.startsWith("/*", at)) { const end = text.indexOf("*/", at); push("comment", end < 0 ? text.length : end + 2); continue; }
        if (letter === '"') { push("string", endOfString(text, at)); continue; }
        const digits = match(NUMBER);
        if (digits) { push("number", at + digits); continue; }
        const letters = match(NAME);
        if (letters) { push(WORDS.has(text.slice(at, at + letters)) ? "word" : "name", at + letters); continue; }
        push("sign", at + (SIGNS.find((sign) => text.startsWith(sign, at)) ?? letter).length);
    }
    return words;
}

export const endOfLine = (text, at) => { const end = text.indexOf("\n", at); return end < 0 ? text.length : end; };
export const startOfLine = (text, at) => text.lastIndexOf("\n", at - 1) + 1;

// A string goes to its closing quote, across the values it holds: "Leaf ${name(1)}". An open one stops with its line.
function endOfString(text, start) {
    let at = start + 1, depth = 0;
    while (at < text.length) {
        const letter = text[at];
        if (letter === "\n" && depth === 0) return at;
        if (letter === "\\" && depth === 0) { at += 2; continue; }
        if (depth === 0 && text.startsWith("${", at)) { depth = 1; at += 2; continue; }
        if (depth > 0) {
            if (letter === '"') { at = endOfString(text, at); continue; }
            if (letter === "{") depth++; else if (letter === "}") depth--;
        } else if (letter === '"') return at + 1;
        at++;
    }
    return text.length;
}

/** A text this reader cannot follow: `at` is the letter where it stopped. */
export class Unread extends Error {
    constructor(message, at) { super(message); this.at = at; }
}

const POWER = { "??": 1, "||": 2, "&&": 3, "==": 4, "!=": 4, "<": 5, "<=": 5, ">": 5, ">=": 5, "..": 6, "..=": 6, "+": 7, "-": 7, "*": 8, "/": 8, "%": 8 };
const OPEN = { "(": ")", "[": "]", "{": "}" };

/** Reads a file: { text, items, comments }. An item is an import, an enum, a record, a function or a statement. */
export function parse(text) {
    const all = cut(text), words = all.filter((word) => word.kind !== "comment"), comments = all.filter((word) => word.kind === "comment");
    const last = { kind: "end", start: text.length, end: text.length, text: "", line: true };
    let at = 0, inside = 0; // inside: how many brackets are open, where a new line ends nothing
    const now = (ahead = 0) => words[at + ahead] ?? last;
    const is = (sign, ahead = 0) => now(ahead).text === sign && now(ahead).kind !== "string";
    const before = () => words[at - 1]?.end ?? 0;
    const take = (sign) => (is(sign) ? words[at++] : null);
    const need = (sign) => take(sign) ?? fail(`'${sign}' is missing`);
    const fail = (message) => { throw new Unread(message, now().start); };
    const name = () => (now().kind === "name" ? words[at++] : fail("a name is missing"));
    const mark = (word) => ({ name: word.text, start: word.start, end: word.end });

    // Goes over what is open here, up to the bracket that closes it.
    function over() {
        const close = OPEN[now().text];
        at++;
        while (!is(close)) {
            if (now() === last) fail(`'${close}' is missing`);
            if (now().kind !== "string" && OPEN[now().text]) over(); else at++;
        }
        at++;
    }
    // A piece that is kept whole: up to a comma, a closing bracket or the end of its line.
    function raw(from) {
        const first = at;
        while (now() !== last && !(now().kind !== "string" && /^[,)\]};]$/.test(now().text))) {
            if (inside === 0 && now().line && at > first) break;
            if (now().kind !== "string" && OPEN[now().text]) over(); else at++;
        }
        return { kind: "raw", start: from, end: before() };
    }
    const type = (stops) => {
        const start = now().start;
        while (now() !== last && !(stops.includes(now().text) && now().kind !== "string") && !(now().line && inside === 0 && before() > start)) {
            if (OPEN[now().text]) over(); else at++;
        }
        return text.slice(start, Math.max(start, before()));
    };
    const listed = (open, close, one) => {
        const list = [];
        need(open);
        inside++;
        while (!is(close)) {
            list.push(one());
            if (!take(",") && !is(close)) fail(`'${close}' is missing`);
        }
        inside--;
        at++;
        return list;
    };

    // ---- values
    function value(power = 0) {
        let left = piece();
        for (;;) {
            const sign = now(), strength = sign.kind === "sign" ? POWER[sign.text] : undefined;
            if (!strength || strength <= power || (sign.line && inside === 0)) return left;
            at++;
            const right = value(strength);
            left = { kind: "binary", sign: sign.text, signStart: sign.start, signEnd: sign.end, left, right, start: left.start, end: right.end };
        }
    }
    function piece() {
        const word = now(), start = word.start;
        if (is("!") || is("-")) {
            at++;
            const inner = piece();
            return { kind: "unary", sign: word.text, value: inner, start, end: inner.end };
        }
        if (word.kind === "number") { at++; return after({ kind: "number", start, end: word.end }); }
        if (word.kind === "string") { at++; return after({ kind: "string", start, end: word.end }); }
        if (is("true") || is("false")) { at++; return { kind: "bool", start, end: word.end }; }
        if (is("null")) { at++; return { kind: "null", start, end: word.end }; }
        if (is("(")) {
            if (isInline()) return raw(start);
            at++;
            inside++;
            const inner = value();
            inside--;
            need(")");
            return after({ kind: "paren", value: inner, start, end: before() });
        }
        if (is("[")) {
            const items = listed("[", "]", () => value());
            return after({ kind: "list", items, start, end: before() });
        }
        if (word.kind === "name") {
            if (is("=>", 1)) return raw(start);
            at++;
            return after({ kind: "name", name: word.text, start, end: word.end });
        }
        if (word.kind === "word" || is("{") || is("<")) return raw(start);
        return fail("a value is missing");
    }
    // `(a, b) => …`: a function written on the spot.
    function isInline() {
        const from = at;
        over();
        const inline = is("=>");
        at = from;
        return inline;
    }
    function after(left) {
        for (;;) {
            if (is(".") || is("?.")) {
                at++;
                const word = now();
                if (word.kind !== "name" && word.kind !== "word") fail("a name is missing");
                at++;
                left = { kind: "member", of: left, name: word.text, nameStart: word.start, start: left.start, end: word.end };
            } else if (is("(") && !(now().line && inside === 0)) {
                const open = now().start;
                const inputs = listed("(", ")", () => {
                    const start = now().start;
                    if (now().kind === "name" && is(":", 1)) {
                        const label = words[at];
                        at += 2;
                        const inner = value();
                        return { label: label.text, value: inner, start, end: inner.end };
                    }
                    const inner = value();
                    return { label: "", value: inner, start, end: inner.end };
                });
                left = { kind: "call", of: left, name: text.slice(left.start, left.end), open, inputs, start: left.start, end: before() };
            } else if (is("[") && !(now().line && inside === 0)) {
                over();
                left = { kind: "raw", start: left.start, end: before() };
            } else return left;
        }
    }

    // ---- statements
    function block() {
        const start = need("{").start, statements = [], outside = inside;
        inside = 0;
        while (!is("}")) {
            if (now() === last) fail("'}' is missing");
            if (take(";")) continue;
            statements.push(statement());
        }
        at++;
        inside = outside;
        return { kind: "block", statements, start, end: before() };
    }
    const asked = () => { need("("); inside++; const inner = value(); inside--; need(")"); return inner; };
    function statement() {
        const word = now(), start = word.start, from = at;
        const done = (made) => { const end = before(); if (is(";") && !now().line) at++; return { ...made, start, end: made.end ?? end, stop: before() }; };
        if (is("var") || is("const")) {
            at++;
            if (now().kind !== "name") { at = from; return done(raw(start)); }
            const own = mark(name()), kind = take(":") ? type(["="]) : "";
            return done({ kind: "set", word: word.text, own, type: kind, value: take("=") ? value() : null });
        }
        if (is("if")) {
            at++;
            const condition = asked();
            if (!is("{")) { at = from; return done(raw(start)); }
            const then = block();
            const other = take("else") ? (is("if") ? { ...statement(), chained: true } : block()) : null;
            return done({ kind: "if", condition, then, other });
        }
        if (is("while")) { at++; const condition = asked(); return done({ kind: "while", condition, body: block() }); }
        if (is("for")) {
            at++;
            need("(");
            const own = mark(name());
            if (!take("in")) { at = from; return done(raw(start)); }
            inside++;
            const items = value();
            inside--;
            need(")");
            return done({ kind: "for", own, items, body: block() });
        }
        if (is("match")) {
            at++;
            const subject = asked(), arms = [];
            need("{");
            const outside = inside;
            inside = 0;
            while (!is("}")) {
                if (now() === last) fail("'}' is missing");
                if (take(",") || take(";")) continue;
                const start = now().start;
                while (!is("=>")) { if (now() === last || is("}")) fail("'=>' is missing"); if (now().kind !== "string" && OPEN[now().text]) over(); else at++; }
                const pattern = { text: text.slice(start, before()), start, end: before() };
                at++;
                const body = is("{") ? block() : value();
                arms.push({ pattern, body, start, end: before() });
            }
            at++;
            inside = outside;
            return done({ kind: "match", subject, arms });
        }
        if (is("return")) { at++; return done({ kind: "return", value: now().line || is("}") || is(";") ? null : value() }); }
        if (is("break") || is("continue")) { at++; return done({ kind: word.text }); }
        if (word.kind === "word" && !["true", "false", "null"].includes(word.text)) return done(raw(start));
        const left = value();
        const sign = now();
        if (["=", "+=", "-=", "*=", "/=", "%="].includes(sign.text) && !sign.line) {
            at++;
            const inner = value();
            return done({ kind: "assign", sign: sign.text, own: { name: text.slice(left.start, left.end), start: left.start, end: left.end }, value: inner });
        }
        return done({ kind: "do", value: left });
    }

    // ---- what a file declares
    const fields = (open, close) => listed(open, close, () => {
        const own = mark(name());
        const kind = take(":") ? type([",", close, "="]) : "";
        const given = take("=") ? value() : null;
        return { ...own, type: kind, given };
    });
    function item() {
        const start = now().start, exported = Boolean(take("export"));
        if (is("import") || is("include")) {
            const word = words[at++].text, from = now().start;
            while (now() !== last && !now().line && !is(";") && !is("{")) at++;
            const path = text.slice(from, before()).replace(/\.$/, "").trim(), names = is("{") ? listed("{", "}", () => mark(name())) : [];
            take(";");
            return { kind: "import", word, path, names, start, end: before() };
        }
        if (is("enum")) {
            at++;
            const own = mark(name());
            return { kind: "enum", own, exported, values: listed("{", "}", () => { const one = mark(name()); if (is("(")) over(); return one; }), start, end: before() };
        }
        if (is("record")) { at++; const own = mark(name()); return { kind: "record", own, exported, fields: fields("{", "}"), start, end: before() }; }
        if (is("fun")) {
            at++;
            const own = mark(name()), inputs = fields("(", ")"), gives = take(":") ? type(["{", "=>"]) : "";
            return { kind: "fun", own, exported, inputs, gives, body: block(), start, end: before() };
        }
        if (exported) fail("a function, a record or an enum is missing");
        return statement();
    }
    const items = [];
    while (now() !== last) if (!take(";")) items.push(item());
    return { text, items, comments };
}

/** The comments that stand just above a place, each on a line of its own: { text, start, end }, or null. */
export function commentAbove(text, start) {
    const line = startOfLine(text, start);
    if (text.slice(line, start).trim()) return null;
    let first = line;
    while (first > 0) {
        const above = startOfLine(text, first - 1);
        if (!/^\s*\/\//.test(text.slice(above, first))) break;
        first = above;
    }
    return first === line ? null : { text: text.slice(first, line), start: first, end: line };
}

/** What a comment says, without its slashes: the first line of a `///` is the title of a function. */
export const said = (comment) => (comment ? comment.text.split("\n").map((line) => line.trim().replace(/^\/\/+\s?/, "")).filter(Boolean) : []);

// ---- the colours of the words, named by one letter as in the blocks of code of the site

/** The words of a text with their colours: [{ start, end, colour }]. What is between them has none. */
export function colours(text) {
    const words = cut(text), out = [];
    words.forEach((word, i) => {
        const next = words[i + 1], last = words[i - 1];
        const colour = word.kind === "comment" ? "c" : word.kind === "number" ? "n" : word.kind === "word" ? (/^(true|false|null)$/.test(word.text) ? "n" : "k")
            : word.kind === "name" ? (next?.text === "(" && !next.line ? (/^\p{Lu}/u.test(word.text) ? "t" : "f") : last?.text === "." ? "r" : /^\p{Lu}/u.test(word.text) ? "t" : "")
            : word.kind === "sign" ? (/^[()[\]{},;:.]$/.test(word.text) ? "p" : "o") : "s";
        if (word.kind !== "string") { if (colour) out.push({ start: word.start, end: word.end, colour }); return; }
        // What a string holds between ${ and } is a value: it has its own colours.
        let from = word.start;
        for (let at = word.start + 1; at < word.end; at++) {
            if (text[at] === "\\") { at++; continue; }
            if (!text.startsWith("${", at)) continue;
            let depth = 1, end = at + 2;
            while (end < word.end && depth > 0) { if (text[end] === "{") depth++; else if (text[end] === "}") depth--; end++; }
            out.push({ start: from, end: at, colour: "s" }, { start: at, end: at + 2, colour: "e" });
            for (const one of colours(text.slice(at + 2, end - 1))) out.push({ start: one.start + at + 2, end: one.end + at + 2, colour: one.colour });
            out.push({ start: end - 1, end, colour: "e" });
            from = end;
            at = end - 1;
        }
        if (from < word.end) out.push({ start: from, end: word.end, colour: "s" });
    });
    return out;
}
