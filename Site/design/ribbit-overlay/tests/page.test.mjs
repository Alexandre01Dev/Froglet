// node --test "tests/*.test.mjs"          the page that page.js makes of a folder
import assert from "node:assert/strict";
import { test } from "node:test";
import { firstPage, near, pageOf, programsOf } from "../page.js";

const read = (address) => decodeURIComponent(address.slice(address.indexOf(",") + 1));
const map = (html) => JSON.parse(/<script type="importmap">(.*?)<\/script>/.exec(html)[1]).imports;
const FILES = {
    "index.html": `<!doctype html>\n<html>\n<head>\n<title>One</title>\n<link rel="stylesheet"\n  href="style.css">\n</head>\n<body>\n<img src="lily.png">\n<script type="module" src="js/main.js"></script>\n<script>let a = 'index';</script>\n</body>\n</html>\n`,
    "style.css": `@import "more.css";\nbody { background: url(lily.png); }`,
    "more.css": `p { color: red; }`,
    "js/main.js": `import { one } from './one.js';\nimport three from 'three';\nwhile (one()) {}\n`,
    "js/one.js": `export const one = () => 0;\n`,
};
const others = { "lily.png": "data:image/png;base64,AAAA" };

test("names from a file to another", () => {
    assert.equal(near("./one.js", "js/main.js"), "js/one.js");
    assert.equal(near("../style.css?2", "js/main.js"), "style.css");
    assert.equal(near("/a/b.js", "js/main.js"), "a/b.js");
});

test("a page keeps its lines, and finds its files", () => {
    const { html, sheets, title } = pageOf(FILES, { others });
    assert.equal(title, "One");
    const lines = html.split("\n"), own = FILES["index.html"].split("\n");
    assert.equal(lines.length, own.length);
    assert.ok(lines[8].includes('<img src="data:image/png;base64,AAAA">'));
    assert.ok(lines[10].includes("let a = 'index';"));
    assert.ok(lines[9].includes('import "app:/js/main.js";'));
    assert.equal(sheets["style.css"], `p { color: red; }\nbody { background: url("data:image/png;base64,AAAA"); }`);
    const modules = map(html), main = read(modules["app:/js/main.js"]);
    assert.ok(main.includes("from 'app:/js/one.js'"));
    assert.ok(main.includes("from 'three'"));
    assert.ok(main.includes("while (ribbit.turn(), one())"));
    assert.ok(main.endsWith("//# sourceURL=app:/js/main.js"));
});

test("a sheet that changes leaves the rest of the page alike", () => {
    const one = pageOf(FILES, { others }), two = pageOf({ ...FILES, "more.css": "p { color: blue; }" }, { others });
    assert.equal(one.bare, two.bare);
    assert.notEqual(one.html, two.html);
    assert.notEqual(pageOf({ ...FILES, "js/one.js": "export const one = () => 1;" }, { others }).bare, one.bare);
});

test("a folder without a page", () => {
    const { html } = pageOf({ "a.css": "p { margin: 0 }", "main.js": "document.title = 'a';" });
    assert.ok(html.includes('data-file="a.css"'));
    assert.ok(html.includes('import "app:/main.js";'));
    assert.equal(firstPage({ "a.html": "", "b.css": "" }), "a.html");
    assert.equal(firstPage({ "a.html": "", "index.html": "" }), "index.html");
    assert.equal(firstPage({ "a.html": "", "index.html": "" }, "a.html"), "a.html");
});

test("the programs of Froglet that a folder starts", () => {
    assert.deepEqual(programsOf({ "main.fletx": "", "roue.flet": "" }), ["main.fletx"]);
    assert.deepEqual(programsOf({ "a.flet": "", "b.fletx": "" }), ["b.fletx"]);
    assert.deepEqual(programsOf({ "index.html": '<script type="application/froglet" src="b.flet"></script>', "main.fletx": "", "b.flet": "" }), ["b.flet"]);
    assert.deepEqual(programsOf({ "index.html": "", "a.css": "" }), []);
});

test("the page of a program", () => {
    const module = { program: { a: 1 }, screen: true, templates: { t1: "<b></b>" }, css: ".a{color:red}", lines: { files: ["/main.fletx"], at: [0, 0, 1, 1] } };
    const made = [{ entry: "main.fletx", module }], alone = pageOf({ "main.fletx": "", "a.moss": "" }, { made, runtime: "export function froglet() {}" });
    assert.ok(alone.html.includes('<template id="t1"><b></b></template>'));
    assert.ok(alone.html.includes('import "app:/main.js";'));
    assert.equal(alone.sheets["main.css"], ".a{color:red}");
    assert.equal(alone.prints, false);
    const own = pageOf({ "index.html": '<!doctype html>\n<body>\n<script type="application/froglet" src="main.fletx"></script>\n</body>', "main.fletx": "" }, { made, runtime: "" });
    assert.equal(own.html.split("\n").length, 4);
    assert.ok(!own.html.includes("application/froglet"));
    assert.equal(pageOf({ "main.flet": "" }, { made: [{ entry: "main.flet", module: { ...module, screen: false, css: "" } }], runtime: "" }).prints, true);
});
