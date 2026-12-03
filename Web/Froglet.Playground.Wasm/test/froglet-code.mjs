#!/usr/bin/env node
// froglet-code.js without a browser: its lexer (pieces cover the source, in order, on seeded random input too), the
// editing helpers (Enter, Tab and Shift+Tab, completion text, positions), the line remapping that keeps a run's
// values on their lines while the reader edits, and the value labels. The DOM side is checked in Chromium
// (frogpkg-proof.mjs); the lexer is also held to the server's highlighter by RunnableTests.
//
//   node Web/Froglet.Playground.Wasm/test/froglet-code.mjs [seed]

import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const wwwroot = join(dirname(fileURLToPath(import.meta.url)), "..", "wwwroot");
const {
    KEYWORDS, lex, valueLabel, remapLines, newlineInsertion, indentLines, wordBefore, plainInsertText, positionOf, offsetOf,
    documentationPage, hoverParts, documentationOf,
} = await import(pathToFileURL(join(wwwroot, "froglet-code.js")).href);

let failures = 0;
let checks = 0;
function check(name, condition, detail = "") {
    checks++;
    if (!condition) {
        failures++;
        console.log(`FAIL ${name}${detail ? ` — ${detail}` : ""}`);
    }
}
const show = value => JSON.stringify(value)?.slice(0, 300);
const classes = source => lex(source).map(piece => `${source.slice(piece.start, piece.end)}:${piece.cls ?? "-"}`);

// ── lexing ──
check("keywords, names, calls, types", show(classes("var p = Point(1);")) ===
    show(["var:tok-kw", " :-", "p:-", " :-", "=:tok-punct", " :-", "Point:tok-fn", "(:tok-punct", "1:tok-num", "):tok-punct", ";:tok-punct"]),
    show(classes("var p = Point(1);")));
check("a capitalised name not called is a type", classes("x is Point")[4] === "Point:tok-type", show(classes("x is Point")));
check("a call across blanks and a comment", classes("f /* c */ (")[0] === "f:tok-fn", show(classes("f /* c */ (")));
check("not across a newline", classes("f\n(")[0] === "f:-", show(classes("f\n(")));
check("numbers with units", show(classes("12px 1.5rem 7min 3mx")) ===
    show(["12px:tok-num", " :-", "1.5rem:tok-num", " :-", "7min:tok-num", " :-", "3:tok-num", "mx:-"]), show(classes("12px 1.5rem 7min 3mx")));
check("a percentage is a number, a remainder is not", show(classes("50% 7%2 7%x 7%(")) ===
    show(["50%:tok-num", " :-", "7:tok-num", "%:tok-punct", "2:tok-num", " :-", "7:tok-num", "%:tok-punct", "x:-", " :-", "7:tok-num", "%:tok-punct", "(:tok-punct"]),
    show(classes("50% 7%2 7%x 7%(")));
check("an interpolated string is one string", show(classes("\"a${f(\"}\")}b\" x")) === show(["\"a${f(\"}\")}b\":tok-str", " :-", "x:-"]),
    show(classes("\"a${f(\"}\")}b\" x")));
check("an unterminated string stops at its line", show(classes("\"abc\nx")) === show(["\"abc:tok-str", "\n:tok-punct", "x:-"]));
check("an unclosed interpolation takes the rest, as the compiler's lexer does", show(classes("\"a${b\nvar x")) === show(["\"a${b\nvar x:tok-str"]));
check("comments", show(classes("// a\n/* b\nc */d")) === show(["// a:tok-com", "\n:tok-punct", "/* b\nc */:tok-com", "d:-"]));
check("an escape takes the next character", show(classes("\"a\\\"b\"")) === show(["\"a\\\"b\":tok-str"]));
// Regression (found by the random sources below): a string ending in a backslash at the very end of the source.
check("a backslash at the end of the source ends the string there", show(lex("x\"ab\\")) ===
    show([{ start: 0, end: 1, cls: null }, { start: 1, end: 5, cls: "tok-str" }]), show(lex("x\"ab\\")));
check("unknown characters have no class", show(classes("#`")) === show(["#:-", "`:-"]));
check("double punctuation", show(classes("a ?? b ??= c")) === show(["a:-", " :-", "??:tok-punct", " :-", "b:-", " :-", "??=:tok-punct", " :-", "c:-"]));
check("true, false and null are keywords", ["true", "false", "null"].every(word => KEYWORDS.includes(word)));

// Seeded random sources: the pieces always cover the source, in order, with no empty piece.
const seed = Number(process.argv[2] ?? 20261203);
let state = seed >>> 0;
const random = () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
};
const ALPHABET = ["var", "x", "Y", "(", ")", "{", "}", "\"", "${", "\\", "/", "*", "//", "/*", "*/", "\n", "\r\n", " ", "\t", "1", ".", "5px",
    "é", "\ud83d", "\udc38", "?", "&", "|", "=", "#", "$", "`"];
let longest = 0;
for (let round = 0; round < 20_000; round++) {
    let source = "";
    for (let piece = Math.floor(random() * 30); piece > 0; piece--) source += ALPHABET[Math.floor(random() * ALPHABET.length)];
    let pieces;
    try {
        pieces = lex(source);
    } catch (error) {
        check(`lex never throws (seed ${seed}, round ${round})`, false, `${error} on ${show(source)}`);
        continue;
    }
    let at = 0;
    let ok = true;
    for (const piece of pieces) {
        if (piece.start !== at || piece.end <= piece.start) ok = false;
        at = piece.end;
    }
    if (!ok || at !== source.length) check(`pieces cover the source (seed ${seed}, round ${round})`, false, show({ source, pieces }));
    longest = Math.max(longest, source.length);
}
const started = performance.now();
lex("var x = \"a${b}\"; // c\n".repeat(3000));
const lexMs = performance.now() - started;
check("64 KiB of code lexes in well under a frame budget per keystroke", lexMs < 200, `${lexMs.toFixed(1)} ms`);

// ── editing ──
let insertion = newlineInsertion("    if (x) {}", 12);
check("Enter between braces opens an indented line and closes the block", insertion.insert === "\n        \n    " && insertion.caretOffset === 9, show(insertion));
insertion = newlineInsertion("    print(x);", 13);
check("Enter keeps the indent", insertion.insert === "\n    " && insertion.caretOffset === 5, show(insertion));
insertion = newlineInsertion("fun f() {", 9);
check("Enter after an opener indents one level more", insertion.insert === "\n    ", show(insertion));
let change = indentLines("a\nb\nc", 0, 3, false);
check("Tab on a selection indents every line it touches", change.start === 0 && change.end === 3 && change.text === "    a\n    b", show(change));
change = indentLines("    a\n  b\n\tc", 0, 12, true);
check("Shift+Tab unindents spaces and tabs", change.text === "a\nb\nc", show(change));
change = indentLines("a\nb\n", 0, 4, false);
check("a selection ending at a line start leaves that line", change.text === "    a\n    b", show(change));
check("the word before the caret", show(wordBefore("print(fie", 9)) === show({ start: 6, word: "fie" }));
check("after a dot, no word", wordBefore("json.", 5).word === "");
check("snippets lose their placeholders", plainInsertText({ label: "f", insertText: "field(${1:name}, $2)$0", insertTextFormat: 2 }) === "field(name, )");
check("plain text stays as it is", plainInsertText({ label: "x", insertText: "a$1" }) === "a$1");
check("the label when there is no text", plainInsertText({ label: "field" }) === "field");
check("positions are 0-based, offsets 1-based in", show(positionOf("ab\ncd", 4)) === show({ line: 1, character: 1 }) &&
    offsetOf("ab\ncd", 2, 2) === 4 && offsetOf("ab\ncd", 9, 1) === 5 && offsetOf("ab\ncd", 1, 99) === 2);

// ── values follow their lines ──
let map = remapLines("a\nb\nc\nd", "a\nb\nNEW\nc\nd");
check("a line inserted moves the values below it", map.get(1) === 1 && map.get(2) === 2 && map.get(3) === 4 && map.get(4) === 5, show([...map]));
map = remapLines("a\nb\nc", "a\nB\nc");
check("a changed line loses its values, the others keep theirs", map.get(1) === 1 && !map.has(2) && map.get(3) === 3, show([...map]));
map = remapLines("a\nb\nc", "a\nc");
check("a deleted line takes its values away", map.get(1) === 1 && !map.has(2) && map.get(3) === 2, show([...map]));
check("labels", valueLabel([{ name: "i", last: "9", count: 10 }, { name: null, last: "\"x\"", count: 1 }]) === "i = 9 ×10   → \"x\"");

// ── the language server's answers, shown as text; the only link is a registry documentation page ──
check("a package symbol's page", documentationPage("frogpkg-docs:/docs/json/1.0.0/api/json#sym-json.field") === "/docs/json/1.0.0/api/json#sym-json.field");
check("a sub-module's page", documentationPage("frogpkg-docs:/docs/json/1.0.0/api/json.format#sym-json.format.object") === "/docs/json/1.0.0/api/json.format#sym-json.format.object");
for (const [name, uri] of [
    ["another scheme", "javascript:alert(1)"],
    ["a URL to another site", "frogpkg-docs://evil.example/docs/json/1.0.0/api/json"],
    ["a full URL", "frogpkg-docs:https://evil.example/"],
    ["a path climbing out", "frogpkg-docs:/docs/json/1.0.0/api/../../../account"],
    ["a page that is not an API page", "frogpkg-docs:/account"],
    ["an encoded slash", "frogpkg-docs:/docs/json/1.0.0/api/json%2f..%2f..#sym-x"],
    ["markup in the anchor", "frogpkg-docs:/docs/json/1.0.0/api/json#sym-<img>"],
    ["not text", 42],
]) check(`no link from ${name}`, documentationPage(uri) === null, String(uri));
let parts = hoverParts({ frogpkg: { signature: "fun field(name: String, value: String): String", doc: "A field.", package: "json", version: "1.0.0", module: "json", path: "/docs/json/1.0.0/api/json#sym-json.field" } });
check("a package hover: signature, doc, link", parts.length === 3 && parts[0].code && parts[1].text === "A field." && parts[2].href === "/docs/json/1.0.0/api/json#sym-json.field", show(parts));
parts = hoverParts({ frogpkg: { signature: "f()", package: "json", version: "1.0.0", path: "//evil.example/x" } });
check("a hover with a bad path has no link", parts.every(part => !part.href), show(parts));
parts = hoverParts({ contents: { kind: "markdown", value: "```froglet\nfun print(value: Any)\n```\n\nPrints a value.\n\nMore." } });
check("a standard hover: its fenced signature, its first paragraph", parts.length === 2 && parts[0].text === "fun print(value: Any)" && parts[1].text === "Prints a value.", show(parts));
check("nothing from a hover without contents", hoverParts(null).length === 0 && hoverParts({ contents: 5 }).length === 0);
check("a completion item's doc, first paragraph, one line", documentationOf({ documentation: { value: "Puts `value`\nbetween quotes.\n\nMore." } }) === "Puts `value` between quotes.");
check("no doc", documentationOf({}) === null && documentationOf({ documentation: 3 }) === null);

console.log(`${failures === 0 ? "ok" : "FAIL"} froglet-code: ${checks} checks, 20000 random sources (seed ${seed}), 64 KiB lexed in ${lexMs.toFixed(1)} ms`);
process.exit(failures === 0 ? 0 : 1);
