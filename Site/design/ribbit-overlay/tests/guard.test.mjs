// node --test "tests/*.test.mjs"          the loops that guard.js finds in a script
import assert from "node:assert/strict";
import { test } from "node:test";
import { guard } from "../guard.js";

const alike = (text) => assert.equal(guard(text), text);

test("each loop counts its turns", () => {
    assert.equal(guard("while (n > 0) {}"), "while (ribbit.turn(), n > 0) {}");
    assert.equal(guard("do { n++ } while (n < 9)"), "do { n++ } while (ribbit.turn(), n < 9)");
    assert.equal(guard("for (let i = 0; i < 9; i++) { for (;;) break; }"), "for (let i = 0;ribbit.turn(),  i < 9; i++) { for (;ribbit.turn(), true;) break; }");
    assert.equal(guard("for (let i = 0, a = [1, (2)]; f(a, ';'); i++);"), "for (let i = 0, a = [1, (2)];ribbit.turn(),  f(a, ';'); i++);");
    assert.equal(guard("`${(() => { while (a) b(); })()}`"), "`${(() => { while (ribbit.turn(), a) b(); })()}`");
});

test("what is no loop stays as it is", () => {
    alike("for (const a of b) c(a); for (const a in b) c(a); for await (const a of b) c(a);");
    alike("'while (a)'; \"for (;;)\"; `while (a) ${b} while (c)`; // while (a)\n/* for (;;) */");
    alike("const a = /while (b)/; if (x) y.replace(/[/(]/g, ''); const c = a / 2, d = (a) / 2 / 3;");
    alike("a.while (b); a.for (b; c; d);");
    alike("while () {}");
    alike("whileTrue(a); meanwhile (b);");
});

test("a script that is half written is not lost", () => {
    for (const text of ["while (a", "for (;;", "`${a", "'a", "/* a", "a = /b", "))}}", "`${`${"]) alike(text);
});

test("the lines stay, and the script still runs", () => {
    const text = "let n = 0;\nfor (let i = 0;\n  i < 3;\n  i++) n += i;\nwhile (n < 10) n++;\nreturn n / 2 / 1;";
    assert.equal(guard(text).split("\n").length, text.split("\n").length);
    let turns = 0;
    assert.equal(new Function("ribbit", guard(text))({ turn() { turns++; } }), 5);
    assert.equal(turns, 12);
});
