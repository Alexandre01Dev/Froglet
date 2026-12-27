// node --test "tests/*.test.mjs"          what check.js says of HTML and CSS
import assert from "node:assert/strict";
import { test } from "node:test";
import { check } from "../check.js";

const say = (files, options) => check(files, options).map(({ file, line, column, message }) => `${file}:${line}:${column} ${message}`);
const css = (text, options) => say({ "a.css": text }, options);
const html = (text, options) => say({ "a.html": text }, options);

test("a sheet that is right has nothing", () => {
    assert.deepEqual(css(`@import "b.css";
/* a { */
:root { --a: { b: c }; --ink: #123 }
.a, .b::before { color: red; content: "}"; background: url(data:image/png;base64,aa;b) }
.c {
  margin: 0;
  grid-template-areas:
    "a b"
    "c d";
  transition: color .2s,
    width 1s;
  &:hover { color: blue }
  @media (min-width: 40em) { color: green }
}
@media (min-width: 40em) and (max-width: 60em) { .d { color: red } }
@font-face { font-family: X; src: url(x.woff2) format("woff2") }
@keyframes k { from { opacity: 0 } 50% { opacity: .5 } to { opacity: 1 } }
.e { }
`), []);
});

test("what is never closed is named where it begins", () => {
    assert.deepEqual(css("h1 {\n  color: red;\n\nh2 { margin: 0; }\n"), ["a.css:1:1 This block has no end: “}” is missing."]);
    assert.deepEqual(css("h1 { color: red; }\n}\n"), ["a.css:2:1 This “}” closes nothing."]);
    assert.deepEqual(css("h1 { color: red; }\n/* so"), ["a.css:2:1 This comment has no end: “*/” is missing."]);
    assert.deepEqual(css("h1 {\n  content: \"a;\n}\n"), ["a.css:2:12 This text has no end: a quotation mark is missing."]);
});

test("a line without its semicolon", () => {
    assert.deepEqual(css("h1 {\n  color: red\n  margin: 0;\n}\n"), ["a.css:2:12 “;” is missing at the end of the line."]);
    assert.deepEqual(css("h1 {\n  color red;\n}\n"), ["a.css:2:3 “:” is missing after the name of the property."]);
});

test("a value or a name that a browser does not know", () => {
    const supports = (name, value) => (name === "color" ? ["inherit", "red"].includes(value) : name === "margin");
    assert.deepEqual(css("h1 { color: rde; }", { supports }), ["a.css:1:13 “color” does not take the value “rde”."]);
    assert.deepEqual(css("h1 { colr: red; }", { supports }), ["a.css:1:6 There is no property “colr”."]);
    assert.equal(check({ "a.css": "h1 { colr: red; }" }, { supports })[0].severity, "warning");
    assert.deepEqual(css("h1 { color: red !important; margin: 0; --x: 1; color: var(--y) }", { supports }), []);
    assert.deepEqual(css("@font-face { src: url(x) }", { supports }), []);
});

test("a page that is right has nothing", () => {
    assert.deepEqual(html(`<!doctype html>
<html lang="en"><head><meta charset="utf-8"><title>a < b</title>
<style>p { color: red }</style>
<script>if (1 < 2) document.write("<h1>")</script></head>
<body>
<!-- <b> -->
<ul><li>one<li>two</ul>
<p>a paragraph<p>another, 1 < 2
<img src="a.png" alt="x > y"><br/>
<svg viewBox="0 0 1 1"><path d="M0 0"/><g><circle r="1"/></g></svg>
<textarea>
<b></textarea>
<table><tr><td>1<td>2</table>
<input value='it"s' disabled>
</body></html>`), []);
});

test("a tag that is never closed", () => {
    assert.deepEqual(html("<main>\n  <h1>One\n  <p>two</p>\n</main>"), ["a.html:2:3 <h1> is never closed: </h1> is missing."]);
    assert.deepEqual(html("<main>\n  <p>two</p>\n"), ["a.html:1:1 <main> is never closed: </main> is missing."]);
    assert.deepEqual(html("<main>\n  <p>two</p></div>\n</main>"), ["a.html:2:13 </div> closes nothing."]);
    assert.deepEqual(html("<p>a</p>\n<h1 class=\"a\"\n<p>b</p>"), ["a.html:2:1 This tag has no end: “>” is missing."]);
    assert.deepEqual(html("<h1 class=\"a>b</h1>"), ["a.html:1:1 This attribute has no end: a quotation mark is missing."]);
    assert.deepEqual(html("<p>a</p>\n<!-- b"), ["a.html:2:1 This comment has no end: “-->” is missing."]);
});

test("a style in a page has its place in the page", () => {
    assert.deepEqual(html("<p>a</p>\n<style>\nh1 { color: red\n</style>"), ["a.html:3:1 This block has no end: “}” is missing."]);
});

test("in French", () => {
    assert.deepEqual(html("<main>\n", { locale: "fr" }), ["a.html:1:1 <main> n’est jamais fermé\u00a0: il manque </main>."]);
    assert.deepEqual(css("h1 {\n  color: red\n  margin: 0;\n}\n", { locale: "fr-FR" }), ["a.css:2:12 Il manque «\u00a0;\u00a0» à la fin de la ligne."]);
});
