// Read just enough of Ccmel/BytecodeWriter.flet's FLBC 1.2 to locate each call
// and the two bytes allowed to change. Compare the entire file, including unread sections.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { join } from "node:path";

const read = name => readFileSync(join(process.argv[2], `${name}.fletbc`));
const original = read("original");
assert.equal(original.subarray(0, 12).toString("hex"), "464c42430100020003000000");
const Add = 17, Subtract = 18, CallFlet = 33;

let at = 12;
function uint() {
    let value = 0, scale = 1;
    for (;;) {
        const byte = original.readUInt8(at++);
        value += (byte & 127) * scale;
        if (byte < 128) return value;
        scale *= 128;
    }
}
function text() {
    const length = uint();
    const start = at;
    at += length;
    return original.toString("utf8", start, at);
}
const sections = new Map();
while (at < original.length) {
    const tag = original[at++];
    const size = uint();
    sections.set(tag, { start: at, end: at + size });
    at += size;
}
assert.equal(at, original.length);
function table(tag, row) {
    const { start, end } = sections.get(tag);
    at = start;
    const rows = Array.from({ length: uint() }, row);
    assert.equal(at, end, `section ${tag} layout`);
    return rows;
}

const strings = table(1, text);
const sources = table(2, () => {
    const path = strings[uint()].replaceAll("\\", "/");
    const body = text();
    return { path, body, offset: at - Buffer.byteLength(body) };
});
const code = table(5, () => {
    const offset = at, op = uint(), operand = uint(), operand2 = uint();
    const source = sources[uint()], start = uint(), length = uint();
    return { offset, op, operand, operand2, source, start, span: source.body.slice(start, start + length) };
});
function skip(count) {
    for (let i = 0; i < count; i++) uint();
}
const functions = table(7, () => {
    const name = strings[uint()], entry = uint();
    skip(4 * uint()); // parameters
    skip(3); // local count and return types
    skip(uint()); // captured locals
    skip(2 * uint()); // captures
    skip(2 * (uint() - 1)); // optional cell types, count plus one
    skip(uint() - 1); // optional capture types
    return { name, source: code[entry].source };
});

function one(rows, predicate, label) {
    const matches = rows.filter(predicate);
    assert.equal(matches.length, 1, `expected exactly one ${label}`);
    return matches[0];
}
const app = one(sources, s => s.path.endsWith("/app/main.flet"), "app");
const yaml = one(sources, s => s.path === "<generated:std.yaml>", "std.yaml");
function calls(source) {
    return code.filter(i => i.source === source && i.op === CallFlet);
}
function checkCall(i, source, name, arity) {
    // Both operands are nonnegative here, so their zigzag encoding is twice their value.
    const target = functions[i.operand / 2];
    assert.equal(target.source, source, `wrong module for ${i.span}`);
    assert.equal(target.name, name, i.span);
    assert.equal(i.operand2, 2 * arity, i.span);
}
checkCall(one(calls(app), i => i.span.startsWith("yaml.parse("), "YAML call"), yaml, "parse", 1);
const yamlAdd = code.find(i => i.source === yaml && i.op === Add);
assert.ok(yamlAdd, "std.yaml must contribute executable arithmetic");

function compare(expected, actual) {
    assert.equal(actual.length, expected.length, "FLBC size");
    const offset = expected.findIndex((byte, i) => byte !== actual[i]);
    assert.equal(offset, -1, `unexpected FLBC difference at byte ${offset}`);
}

const kernels = [
    { id: "wrapsum", alias: "words", expression: "int32(left) + int32(right)" },
    { id: "capsum", alias: "scores", expression: "left + right" },
];
for (const k of kernels) {
    const wrapper = one(sources, s => s.path.includes(`/${k.id}/.lowered/math.${k.id}.`), k.id);
    const kernel = one(sources, s => s.path.endsWith(`/${k.id}/kernel/add.flet`), `${k.id} kernel`);
    const uses = calls(app).filter(i => i.span.startsWith(`${k.alias}.increment(`));
    assert.equal(uses.length, 4, `${k.id} direct and nested calls`);
    for (const use of uses) checkCall(use, wrapper, "increment", 1);
    k.call = one(code, i => i.source === wrapper && i.op === CallFlet, `${k.id} kernel call`);
    checkCall(k.call, kernel, "add", 2);
    k.add = one(code, i => i.source === kernel && i.op === Add && i.span === k.expression, k.expression);
}
for (const k of kernels) {
    const add = k.add;
    // Both kernel sources are ASCII. The span starts at the left operand.
    const plus = add.source.offset + add.start + k.expression.indexOf("+");
    assert.equal(original[plus], 0x2b);
    const expected = Buffer.from(original);
    expected[plus] = 0x2d;
    expected[add.offset] = Subtract;
    const actual = read(k.id);
    compare(expected, actual);
    console.log(`ok   ${k.id}: only '+' and Add changed in ${actual.length} bytes`);

    // Make sure an extra change in shared code or the sibling's call cannot pass.
    const sibling = kernels.find(other => other !== k);
    const mutant = Buffer.from(actual);
    mutant[yamlAdd.offset] = Subtract;
    assert.throws(() => compare(expected, mutant), /unexpected FLBC difference/);
    const redirected = Buffer.from(actual);
    assert.ok(sibling.call.operand < 128 && k.call.operand < 128, "one-byte call indices");
    redirected[sibling.call.offset + 1] = k.call.operand;
    assert.throws(() => compare(expected, redirected), /unexpected FLBC difference/);
    console.log(`ok   rejected a std.yaml mutation and a redirected ${sibling.id} call`);
}
