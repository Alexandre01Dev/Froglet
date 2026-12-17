// mod_parts.mjs <page.js> [executed.json]: where the bytes of a page module (written by PageWriter.flet's moduleJson) are.
// Scratch analysis for the web-weight handover; not part of the repository.
import { readFileSync } from "node:fs";
import { gzipSync, brotliCompressSync, constants } from "node:zlib";

const sz = (s) => {
    const b = Buffer.from(s);
    return [b.length, gzipSync(b, { level: 9 }).length,
        brotliCompressSync(b, { params: { [constants.BROTLI_PARAM_QUALITY]: 11, [constants.BROTLI_PARAM_SIZE_HINT]: b.length } }).length];
};
const text = readFileSync(process.argv[2], "utf8");
const start = text.indexOf("run(") + 4;
const end = text.lastIndexOf(");");
const json = text.slice(start, end);
const M = Function("return " + json)();
const executed = process.argv[3] ? JSON.parse(readFileSync(process.argv[3], "utf8")) : null;

const row = (name, s, note = "") => console.log(
    "  " + name.padEnd(34) + String(s[0]).padStart(9) + String(s[1]).padStart(9) + String(s[2]).padStart(9) + "  " + note);
console.log("  " + "part".padEnd(34) + "raw".padStart(9) + "gzip-9".padStart(9) + "br-11".padStart(9));
row("whole file", sz(text));
for (const k of ["ops", "natives", "records", "enums", "classes", "consts", "funcs", "code"]) {
    row("section " + k, sz(JSON.stringify(M[k])), k == "code" ? `${M.code.length / 3} instructions` :
        k == "funcs" ? `${M.funcs.length} functions` : k == "consts" ? `${M.consts.length} constants` :
        k == "classes" ? `${M.classes.length} classes` : k == "records" ? `${M.records.length} records` :
        k == "natives" ? `${Object.keys(M.natives).length} natives` : "");
}
// The code as the file writes it (triples joined by commas, a line every 64): its own size.
const codeText = text.slice(text.indexOf('"code":['));
row("code as written", sz(codeText));

// Constants: strings and what they are.
const strs = M.consts.filter((c) => typeof c == "string");
row("constants: strings", sz(JSON.stringify(strs)), `${strs.length} strings`);
const typeNames = new Set();
const opName = (i) => M.ops[M.code[i * 3]];
const n = M.code.length / 3;
const byOp = {};
for (let i = 0; i < n; i++) {
    const o = opName(i);
    byOp[o] = (byOp[o] || 0) + 1;
    if (o == "CheckType" || o == "CastType" || o == "TypeIs") typeNames.add(M.consts[M.code[i * 3 + 1]]);
}
console.log("  instructions by operation: " + Object.entries(byOp).sort((a, b) => b[1] - a[1]).map(([k, v]) => k + " " + v).join(", "));
const checks = {};
for (let i = 0; i < n; i++) {
    const o = opName(i);
    if (o == "CheckType" || o == "CastType") {
        const t = M.consts[M.code[i * 3 + 1]];
        checks[t] = (checks[t] || 0) + 1;
    }
}
console.log("  CheckType/CastType instructions by type: " + Object.entries(checks).sort((a, b) => b[1] - a[1]).map(([k, v]) => k + " " + v).join(", "));

// Names: functions, records and their fields, classes, fields and methods, enums, operations, natives.
const fnNames = M.funcs.map((f) => f[0]);
row("names: functions", sz(JSON.stringify(fnNames)), `${fnNames.length}`);
row("names: operations", sz(JSON.stringify(M.ops)), `${M.ops.length}`);
row("names: natives", sz(JSON.stringify(M.natives)), "");

// Reachability: function i spans [entry_i, next entry); the top-level code is [0, first entry).
const order = M.funcs.map((f, i) => [f[1], i]).sort((a, b) => a[0] - b[0]);
const spans = new Map();
for (let k = 0; k < order.length; k++) spans.set(order[k][1], [order[k][0], k + 1 < order.length ? order[k + 1][0] : n]);
const firstEntry = order.length ? order[0][0] : n;
const methodsByName = {};
for (const c of M.classes) for (const [name, id] of Object.entries(c[3])) (methodsByName[name] ||= new Set()).add(id);
const reached = new Set();
const work = [];
const visitRange = ([a, b]) => {
    for (let i = a; i < b; i++) {
        const o = opName(i), x = M.code[i * 3 + 1];
        if (o == "CallFlet" || o == "MakeClosure") work.push(x);
        if (o == "CallObjectMethod" || o == "CallNativeMethod" || o == "GetNativeProperty") for (const id of methodsByName[M.consts[x]] || []) work.push(id);
    }
};
visitRange([0, firstEntry]);
if (M.app >= 0) work.push(M.app);
if (M.start >= 0) work.push(M.start);
while (work.length) {
    const f = work.pop();
    if (reached.has(f)) continue;
    reached.add(f);
    visitRange(spans.get(f));
}
let reachedIns = 0, unreachedIns = 0;
const unreached = [];
for (let f = 0; f < M.funcs.length; f++) {
    const [a, b] = spans.get(f);
    if (reached.has(f)) reachedIns += b - a; else { unreachedIns += b - a; unreached.push(M.funcs[f][0]); }
}
console.log(`  functions: ${M.funcs.length}, reached from the top-level code and App/start: ${reached.size}, never reached: ${M.funcs.length - reached.size}`);
console.log(`  instructions: ${n}, top-level ${firstEntry}, in reached functions ${reachedIns}, in never-reached functions ${unreachedIns}`);
// A module without the never-reached functions: their instructions and their entries out (sizes only, indexes kept).
const keepCode = [];
for (let i = 0; i < firstEntry; i++) keepCode.push(M.code[i * 3], M.code[i * 3 + 1], M.code[i * 3 + 2]);
for (const f of [...reached]) { const [a, b] = spans.get(f); for (let i = a; i < b; i++) keepCode.push(M.code[i * 3], M.code[i * 3 + 1], M.code[i * 3 + 2]); }
const usedConsts = new Set();
const constOps = new Set(["LoadConstant", "CheckType", "TypeIs", "CastType", "CallObjectMethod", "CallNativeMethod", "GetNativeProperty", "CreateNativePropertyReference"]);
for (let i = 0; i < keepCode.length; i += 3) if (constOps.has(M.ops[keepCode[i]])) usedConsts.add(keepCode[i + 1]);
for (let i = 0; i < keepCode.length; i += 3) if (M.ops[keepCode[i]] == "EnterTry") usedConsts.add(keepCode[i + 2]);
const slim = { ...M, funcs: M.funcs.filter((f, i) => reached.has(i)), code: keepCode, consts: M.consts.map((c, i) => usedConsts.has(i) ? c : null) };
row("module, reached functions only", sz(JSON.stringify(slim)), `${keepCode.length / 3} instructions, ${usedConsts.size} constants used`);
row("module as JSON.stringify", sz(JSON.stringify(M)), "(the same module, no line breaks)");
console.log("  never reached (first 60): " + unreached.slice(0, 60).join(" "));
if (executed) {
    const ran = new Set(Object.keys(executed.functions || {}));
    const ranIds = M.funcs.map((f, i) => i).filter((i) => ran.has(M.funcs[i][0]));
    let ranIns = 0;
    for (const f of ranIds) { const [a, b] = spans.get(f); ranIns += b - a; }
    console.log(`  run in the browser (the page's actions): ${ranIds.length} functions by name, ${ranIns} instructions in them`);
    console.log("  operations run: " + Object.entries(executed.ops || {}).sort((a, b) => b[1] - a[1]).map(([k, v]) => k + " " + v).join(", "));
    console.log("  type checks run ($is, by type): " + Object.entries(executed.is || {}).sort((a, b) => b[1] - a[1]).map(([k, v]) => k + " " + v).join(", "));
    console.log("  members run ($mem, by name): " + Object.entries(executed.mem || {}).sort((a, b) => b[1] - a[1]).map(([k, v]) => k + " " + v).join(", "));
    console.log("  natives run: " + Object.entries(executed.natives || {}).sort((a, b) => b[1] - a[1]).map(([k, v]) => k + " " + v).join(", "));
}
