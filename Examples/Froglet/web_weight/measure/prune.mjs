// prune.mjs <built page folder> <out folder> <module.js name> [steps]: a prototype of the W1 cuts, made on a copy of
// a page that frog build --target web wrote. Scratch, for measuring only. Steps (comma list, default all):
//   fun   drop the module's functions never reached from its top-level code and App/start (relocated, renumbered)
//   const keep only the constants the kept code names (renumbered)
//   nat   keep only the NATIVE entries the module calls
//   mem   keep only the member cases ($mem) whose names the module uses
//   ops   keep only the cases of the interpreter's switch whose operations the module uses
//   dce   drop the runtime's top-level const/class statements nothing kept refers to (to a fixed point)
import { readFileSync, writeFileSync, mkdirSync, readdirSync, copyFileSync } from "node:fs";
import { join } from "node:path";

const [inDir, outDir, modName, stepsArg] = process.argv.slice(2);
const steps = new Set((stepsArg || "fun,const,nat,mem,ops,dce").split(","));
mkdirSync(outDir, { recursive: true });
for (const f of readdirSync(inDir)) copyFileSync(join(inDir, f), join(outDir, f));

const text = readFileSync(join(inDir, modName), "utf8");
const head = text.slice(0, text.indexOf("run(") + 4), tail = text.slice(text.lastIndexOf(");"));
const M = Function("return " + text.slice(head.length, text.length - tail.length))();
const n = M.code.length / 3;
const op = (i) => M.ops[M.code[i * 3]];

// --- the module ---
const order = M.funcs.map((f, i) => [f[1], i]).sort((a, b) => a[0] - b[0]);
const spans = new Map();
for (let k = 0; k < order.length; k++) spans.set(order[k][1], [order[k][0], k + 1 < order.length ? order[k + 1][0] : n]);
const firstEntry = order.length ? order[0][0] : n;
const methodsByName = {};
for (const c of M.classes) for (const [name, id] of Object.entries(c[3])) (methodsByName[name] ||= new Set()).add(id);
const reached = new Set();
if (steps.has("fun")) {
    const work = [];
    const visit = ([a, b]) => {
        for (let i = a; i < b; i++) {
            const o = op(i), x = M.code[i * 3 + 1];
            if (o == "CallFlet" || o == "MakeClosure") work.push(x);
            if (o == "CallObjectMethod" || o == "CallNativeMethod" || o == "GetNativeProperty") for (const id of methodsByName[M.consts[x]] || []) work.push(id);
        }
    };
    visit([0, firstEntry]);
    for (const f of [M.app, M.start]) if (f >= 0) work.push(f);
    while (work.length) { const f = work.pop(); if (!reached.has(f)) { reached.add(f); visit(spans.get(f)); } }
} else for (let f = 0; f < M.funcs.length; f++) reached.add(f);

// New instruction positions: the top-level code, then the kept functions in their order.
const keptRanges = [[0, firstEntry]];
for (const [entry, f] of order) if (reached.has(f)) keptRanges.push(spans.get(f));
const newIp = new Int32Array(n + 1).fill(-1);
let at = 0;
for (const [a, b] of keptRanges) for (let i = a; i < b; i++) newIp[i] = at++;
newIp[n] = at;
const fidMap = new Map();
const funcs = [];
for (let f = 0; f < M.funcs.length; f++) if (reached.has(f)) { fidMap.set(f, funcs.length); const x = M.funcs[f].slice(); x[1] = newIp[x[1]]; funcs.push(x); }
const K_A = new Set(["LoadConstant", "CheckType", "TypeIs", "CastType", "CallObjectMethod", "CallNativeMethod", "GetNativeProperty", "CreateNativePropertyReference"]);
const usedOps = new Map(), opNames = [];
const constMap = new Map(), consts = [];
const compact = steps.has("const") && M.classes.length == 0;
const K = (k) => { if (!compact) return k; if (!constMap.has(k)) { constMap.set(k, consts.length); consts.push(M.consts[k]); } return constMap.get(k); };
const code = [];
const natives = {};
for (const [a, b] of keptRanges) for (let i = a; i < b; i++) {
    const o = op(i);
    let x = M.code[i * 3 + 1], y = M.code[i * 3 + 2];
    if (o == "Jump" || o == "JumpIfFalse") x = newIp[x];
    if (o == "EnterTry") { x = newIp[x]; y = K(y); }
    if (o == "CallFlet" || o == "MakeClosure") x = fidMap.get(x);
    if (K_A.has(o)) x = K(x);
    if (o == "CallNative") natives[x] = M.natives[x];
    if (!usedOps.has(o)) { usedOps.set(o, opNames.length); opNames.push(o); }
    code.push(usedOps.get(o), x, y);
}
const classes = M.classes.map((c) => { const m = {}; for (const [k, id] of Object.entries(c[3])) if (fidMap.has(id)) m[k] = fidMap.get(id); return [c[0], c[1], c[2], m, c[4]]; });
const P = { ...M, ops: opNames, natives, classes, consts: compact ? consts : M.consts, funcs, code,
    app: M.app >= 0 ? fidMap.get(M.app) : -1, start: M.start >= 0 ? fidMap.get(M.start) : -1 };
writeFileSync(join(outDir, modName), head + JSON.stringify(P) + tail);

// --- the runtime ---
let rt = readFileSync(join(inDir, "froglet-vm.js"), "utf8");
const memberNames = new Set();
for (let i = 0; i < code.length; i += 3) {
    const o = opNames[code[i]];
    if (o == "CallObjectMethod" || o == "CallNativeMethod" || o == "GetNativeProperty" || o == "CreateNativePropertyReference") memberNames.add(P.consts[code[i + 1]]);
}
const nativeNames = new Set(Object.values(natives));

// NATIVE: its entries [D+"name"]:… or "std.x":…, cut at the commas between them.
if (steps.has("nat")) {
    const s = rt.indexOf("const NATIVE={"), e = rt.indexOf("};\n", s);
    const body = rt.slice(s + 14, e);
    const entries = [];
    let d = 0, q = null, from = 0;
    for (let i = 0; i < body.length; i++) {
        const c = body[i];
        if (q) { if (c == "\\") i++; else if (c == q) q = null; continue; }
        if (c == '"' || c == "'" || c == "`") { q = c; continue; }
        if ("([{".includes(c)) d++; else if (")]}".includes(c)) d--;
        else if (c == "," && d == 0) { entries.push(body.slice(from, i)); from = i + 1; }
    }
    entries.push(body.slice(from));
    const kept = entries.filter((x) => {
        const m = /^\s*(?:\[D\+"([^"]+)"\]|"([^"]+)")\s*:/.exec(x);
        if (!m) return true;
        const name = m[1] ? "std.dom." + m[1] : m[2];
        return nativeNames.has(name);
    });
    rt = rt.slice(0, s + 14) + kept.map((x) => x.trim()).join(",") + rt.slice(e);
    // The listener loop adds addEventListener/removeEventListener: kept only when the module calls one.
    if (![...nativeNames].some((x) => /EventListener$/.test(x))) rt = rt.replace(/^for\(const t of\["Document","Element","Window"\]\).*$/m, "");
}
// $mem: a run of case labels and its body goes when none of its labels is used (a switch's last case stays).
if (steps.has("mem")) {
    const s = rt.indexOf("const $mem=("), e = rt.indexOf("\n$E(\"FLET2404\"", s);
    let body = rt.slice(s, e);
    const labels = [...body.matchAll(/case"([^"]+)":/g)].map((m) => ({ i: m.index, name: m[1], end: m.index + m[0].length }));
    const cut = [];
    let k = 0;
    while (k < labels.length) {
        let j = k;
        while (j + 1 < labels.length && labels[j + 1].i == labels[j].end) j++;
        const next = labels[j + 1];
        const segEnd = next ? next.i : -1;
        const seg = next ? body.slice(labels[k].i, segEnd) : null;
        const used = labels.slice(k, j + 1).some((l) => memberNames.has(l.name));
        if (!used && seg && !seg.includes("switch(") && !seg.includes("else")) cut.push([labels[k].i, segEnd]);
        k = j + 1;
    }
    for (const [a, b] of cut.reverse()) body = body.slice(0, a) + body.slice(b);
    rt = rt.slice(0, s) + body + rt.slice(e);
}
// The interpreter's switch: a line "case N:…" goes when none of its operations is used.
if (steps.has("ops")) {
    const OPS = JSON.parse(rt.slice(rt.indexOf("const OPS=") + 10, rt.indexOf("];", rt.indexOf("const OPS=")) + 1).replace(/\n/g, ""));
    const used = new Set(opNames.map((x) => OPS.indexOf(x)));
    rt = rt.split("\n").filter((line) => {
        const m = line.match(/^case (\d+):(?:case (\d+):)?/);
        if (!m) return true;
        return used.has(+m[1]) || (m[2] !== undefined && used.has(+m[2]));
    }).join("\n");
}
// Statement-level dead code: a top-level `const X=` or `class X` nothing else refers to goes, until none goes.
if (steps.has("dce")) {
    let changed = true;
    while (changed) {
        changed = false;
        const lines = rt.split("\n");
        // top-level statements: a line that starts with const/class and whose previous statement closed (heuristic:
        // the line before ends with ";" or "}" or is empty).
        const depth = depthMap(rt);
        const bounds = [];
        let off = 0;
        for (let i = 0; i < lines.length; i++) {
            if (depth[off] == 0 && /^(const |class |let |for\(|export function |function )/.test(lines[i])) bounds.push(i);
            off += lines[i].length + 1;
        }
        const stmts = bounds.map((i, k) => ({ i, e: k + 1 < bounds.length ? bounds[k + 1] : lines.length }))
            .filter((st) => /^(const|class) [$\w]+/.test(lines[st.i]) && !lines[st.i].startsWith("const OPS") && !/^const [$\w]+=[^;]*,[$\w]+=/.test(lines[st.i]));
        for (const st of stmts) {
            const name = /^(?:const|class) ([$\w]+)/.exec(lines[st.i])[1];
            const others = lines.slice(0, st.i).join("\n") + "\n" + lines.slice(st.e).join("\n");
            const re = new RegExp("(^|[^$\\w.])" + name.replace(/\$/g, "\\$") + "(?![$\\w])");
            if (!re.test(others)) {
                lines.splice(st.i, st.e - st.i);
                rt = lines.join("\n");
                changed = true;
                break;
            }
        }
    }
}
writeFileSync(join(outDir, "froglet-vm.js"), rt);
console.log(`module: ${funcs.length}/${M.funcs.length} functions, ${code.length / 3}/${n} instructions, ${P.consts.length}/${M.consts.length} constants, ${opNames.length} operations, ${Object.keys(natives).length} natives, ${memberNames.size} member names`);

// Bracket depth at each character, followed through strings, template literals and regular expressions.
function depthMap(src) {
    const depthAt = new Int32Array(src.length + 1);
    let d = 0, i = 0, prev = ";";
    const tpl = [];
    while (i < src.length) {
        depthAt[i] = d;
        const c = src[i];
        if (c == '"' || c == "'") {
            const q = c; i++;
            while (i < src.length && src[i] != q) { if (src[i] == "\\") i++; depthAt[i] = d; i++; }
            i++; prev = "a"; continue;
        }
        if (c == "`" || (c == "}" && tpl.length && tpl[tpl.length - 1] == d)) {
            if (c == "}") { tpl.pop(); d--; }
            i++;
            while (i < src.length && src[i] != "`") {
                if (src[i] == "\\") { i += 2; continue; }
                if (src[i] == "$" && src[i + 1] == "{") { d++; tpl.push(d); i += 2; break; }
                depthAt[i] = d; i++;
            }
            if (src[i] == "`") { i++; prev = "a"; }
            continue;
        }
        if (c == "/" && "(,=:[!&|?{};+-*%<>~^\n".includes(prev)) {
            i++; let cls = false;
            while (i < src.length && (src[i] != "/" || cls)) { if (src[i] == "\\") i++; else if (src[i] == "[") cls = true; else if (src[i] == "]") cls = false; i++; }
            i++; while (/[a-z]/.test(src[i] || "")) i++;
            prev = "a"; continue;
        }
        if ("([{".includes(c)) d++;
        else if (")]}".includes(c)) d--;
        if (!/\s/.test(c)) prev = c;
        i++;
    }
    return depthAt;
}
