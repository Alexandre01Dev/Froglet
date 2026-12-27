// Translates a module of froglet-vm.js (the bytecode `frog build --target web` writes) into JavaScript, once, when it is
// built: the engine then compiles it as it does any script, instead of running an interpreter that runs the compiler.
// Made for the page compiler, whose module it speeds up; the reader's programs stay on the interpreter, which can stop them.
//
//   node translate.mjs <module.json> <runtime.mjs> <out.js> [--call name,name] [--host <file.js>] [--no-async] [--checked] [--names]
//
// The output is one ES module: the page runtime (its values and helpers), the faster helpers below, each function of the
// module as a JavaScript function, `call(name, ...arguments)` for the functions named by --call (by default those of
// src/main.flet), and `reset()`, which gives every variable of the program its first value again. The text of --host goes
// in after the runtime: it adds to NATIVE the host functions the page has no other way to give.
//
// How a function is made. Its instructions are cut into blocks at the jumps. The operand stack disappears: what a block
// pushes and pops becomes nested expressions, in the order the instructions compute them; what is left on the stack at the
// end of a block waits in a variable. Jumps become labelled blocks and `for(;;)` loops (the code comes from structured
// source, so they nest). A function with a `try`, or whose jumps do not nest, is a `switch` in a loop instead.
//
// What is taken for granted, because the program translated is one that the compiler has checked and that runs natively: a
// value is of the type it was declared (CheckType and CastType only turn an Int into a Float where one is declared), and a
// collection does not change while a loop goes through it. --checked keeps the type checks, to compare the two.
import { readFileSync, writeFileSync } from "node:fs";
const [modulePath, runtimePath, outPath, ...flags] = process.argv.slice(2);
const checked = flags.includes("--checked"), named = flags.includes("--names");
const option = (name) => (flags.includes(name) ? flags[flags.indexOf(name) + 1] : null);
const M = JSON.parse(readFileSync(modulePath, "utf8"));
const n = M.code.length / 3, ops = M.ops, code = M.code, K = M.consts;
const opAt = (i) => ops[code[i * 3]], aAt = (i) => code[i * 3 + 1], bAt = (i) => code[i * 3 + 2];
const entries = [...new Set(M.funcs.map((f) => f[1]))].sort((x, y) => x - y);
const endOf = new Map(entries.map((e, k) => [e, entries[k + 1] ?? n]));

// ---- What each operation takes from the stack and leaves on it
const payload = (a, b) => M.enums[a][2][b];
const EFFECT = {
  LoadConstant: [0, 1], LoadGlobal: [0, 1], StoreGlobal: [1, 0], LoadLocal: [0, 1], StoreLocal: [1, 0], CreateLocalReference: [0, 1], CreateGlobalReference: [0, 1],
  CreateObjectFieldReference: [1, 1], CreateNativePropertyReference: [1, 1], CreateIndexReference: [2, 1], LoadReference: [1, 1], StoreReference: [2, 1], StoreReferenceDiscard: [2, 0],
  CheckType: [1, 1], TypeIs: [1, 1], CopyValue: [1, 1], Duplicate: [0, 1], Add: [2, 1], Subtract: [2, 1], Multiply: [2, 1], Divide: [2, 1], Remainder: [2, 1], Negate: [1, 1], Not: [1, 1],
  Equal: [2, 1], NotEqual: [2, 1], Less: [2, 1], LessOrEqual: [2, 1], Greater: [2, 1], GreaterOrEqual: [2, 1], ToBoolean: [1, 1], Jump: [0, 0], JumpIfFalse: [1, 0],
  CallFlet: (a, b) => [b, 1], CallObjectMethod: (a, b) => [b + 1, 1], CallNative: (a, b) => [b, 1], CreateObject: [0, 1], CreateError: (a) => [a == 2 ? 2 : 1, 1], GetObjectField: [1, 1],
  SetObjectField: [2, 1], InitializeObjectField: [2, 1], CreateList: (a) => [a, 1], CreateMap: (a) => [2 * a, 1], GetIndex: [2, 1], SetIndex: [3, 1], SliceList: [4, 1],
  GetIterationVersion: [1, 1], GetIterationCount: [2, 1], GetIterationItem: [3, 1], GetIterationValue: [3, 1], CheckRangeStep: [0, 0], EnterTry: [0, 0], LeaveTry: [0, 0], LeaveCatch: [0, 0],
  Throw: (a) => [a == 1 ? 0 : 1, 0], GetNativeProperty: [1, 1], CallNativeMethod: (a, b) => [b + 1, 1], Return: [1, 0], Pop: [1, 0], Halt: [0, 0], MakeClosure: [0, 1], LoadUpvalue: [0, 1],
  StoreUpvalue: [1, 0], CreateUpvalueReference: [0, 1], CallValue: (a, b) => [b + 1, 1], FreshLocalCell: [0, 0], FreshGlobalCell: [0, 0], MakeEnum: (a, b) => [payload(a, b), 1], IsEnumVariant: [1, 1],
  GetEnumPayload: [1, 1], MakeRecord: (a, b) => [b, 1], CopyRecord: [1, 1], GetRecordField: [1, 1], UpdateRecordField: [2, 1], CreateCollection: (a, b) => [b == 1 ? 1 : 0, 1], CastType: [1, 1],
};
const effect = (i) => { const e = EFFECT[opAt(i)]; if (!e) throw new Error("translate.mjs: no translation of " + opAt(i)); return typeof e === "function" ? e(aAt(i), bAt(i)) : e; };

// ---- Things named once in the output
const quote = (s) => JSON.stringify(s).replace(/\u2028/g, "\\u2028").replace(/\u2029/g, "\\u2029");
const texts = new Map(); // a long or repeated String constant -> its variable
const uses = new Map();
for (let i = 0; i < n; i++) if (opAt(i) === "LoadConstant" && typeof K[aAt(i)] === "string") uses.set(K[aAt(i)], (uses.get(K[aAt(i)]) ?? 0) + 1);
const constant = (c) => {
  if (c === null || typeof c === "boolean") return { t: String(c), ty: c === null ? "0" : "b", st: true };
  if (typeof c === "number") return { t: c < 0 ? `(${c})` : String(c), ty: "n", st: true, num: true };
  if (typeof c === "string") {
    const q = quote(c);
    if (q.length > 12 && uses.get(c) > 1) { if (!texts.has(c)) texts.set(c, "k" + texts.size); return { t: texts.get(c), ty: "s", st: true, str: true }; }
    return { t: q, ty: "s", st: true, str: true };
  }
  if ("F" in c) return { t: `new $F(${Number(c.F) === Infinity ? "Infinity" : Number(c.F)})`, ty: "f", st: true };
  if ("I" in c) return { t: BigInt(c.I) + "n", ty: "n", st: true };
  throw new Error("translate.mjs: a constant of another kind: " + JSON.stringify(c));
};
const enums = new Map(); // a variant without a payload is one object
const variant = (a, b) => { const k = `e${a}_${b}`; enums.set(k, [a, b]); return k; };
const helpers = new Map(); // name -> its definition
const helper = (name, text) => { if (!helpers.has(name)) helpers.set(name, text); return name; };
const id = (s) => /^[A-Za-z_$][\w$]*$/.test(s) ? s : null;

// The method a call by name reaches, when every class that has the name has the same function: no lookup.
const byName = new Map();
for (const c of M.classes) for (const k of Object.keys(c[3])) (byName.get(k) ?? byName.set(k, new Set).get(k)).add(c[3][k]);
const methodCall = (name, argc) => {
  const found = byName.get(name);
  if (found?.size === 1) { const [f] = found; if (M.funcs[f][2] === argc + 1) return "f" + f; }
  const args = Array.from({ length: argc }, (_, k) => "abcdefghijklmnopqrstuvwxyz"[k]).join(",");
  return helper(`m${argc}_${name.replace(/\W/g, "_")}`, `const m${argc}_${name.replace(/\W/g, "_")}=(o${argc ? "," + args : ""})=>o.c.m[${quote(name)}](o${argc ? "," + args : ""});`);
};

// ---- Types
const CLASSES = new Set(M.classes.flatMap((c) => [c[0], ...c[1]]));
const ENUMS = new Map(M.enums.map((e, k) => [e[0], k]));
const typeTest = (v, t) => { // v is a variable or used once
  if (t.endsWith("?")) return `_nu(${v},${helper("t_" + helpers.size, `const t_${helpers.size}=v=>${typeTest("v", t.slice(0, -1))};`)})`;
  if (t === "Any") return `(${v}!==null)`;
  if (t === "String") return `(typeof ${v}=="string")`;
  if (t === "Bool") return `(typeof ${v}=="boolean")`;
  if (t === "Int") return `$I(${v})`;
  if (/^List(<|$)/.test(t)) return `Array.isArray(${v})`;
  if (/^Map(<|$)/.test(t)) return `(${v} instanceof Map)`;
  // A runtime error can be a built-in value or a user-defined subclass.
  if (t === "Error") return `$is(${v},"Error")`;
  if (CLASSES.has(t)) return `_ic(${v},${constant(t).t})`;
  if (ENUMS.has(t)) return `_ie(${v},E[${ENUMS.get(t)}])`;
  return `$is(${v},${quote(t)})`;
};

// ---- One function
function translate({ name, entry, end, params, locals, cells, floats, returnsFloat, header }) {
  const cell = new Set(cells);
  // Blocks: cut at every jump's target and after every jump, return, throw and EnterTry.
  const cuts = new Set([entry]);
  let tries = false;
  for (let i = entry; i < end; i++) {
    const o = opAt(i);
    if (o === "Jump" || o === "JumpIfFalse" || o === "EnterTry") { cuts.add(aAt(i)); cuts.add(i + 1); if (o === "EnterTry") tries = true; }
    else if (o === "Return" || o === "Throw" || o === "Halt") cuts.add(i + 1);
  }
  const starts = [...cuts].filter((c) => c >= entry && c < end).sort((x, y) => x - y);
  const at = new Map(starts.map((s, k) => [s, k]));
  const all = starts.map((s, k) => ({ start: s, end: starts[k + 1] ?? end }));
  const target = (i) => { const t = at.get(i); if (t === undefined) throw new Error(`${name}: a jump out of the function`); return t; };
  for (const [k, b] of all.entries()) {
    const last = b.end - 1, o = opAt(last);
    b.next = o === "Jump" ? [target(aAt(last))] : o === "JumpIfFalse" ? [k + 1, target(aAt(last))] : o === "Return" || o === "Throw" || o === "Halt" ? [] : o === "EnterTry" ? [k + 1] : [k + 1];
    if (o === "EnterTry") b.handler = target(aAt(last));
  }
  // What is on the stack where each block begins: for each place, the instruction that put it there, or a merge.
  const first = [[]], work = [0];
  const meet = (t, stack) => {
    if (!first[t]) { first[t] = [...stack]; work.push(t); return; }
    if (first[t].length !== stack.length) throw new Error(`${name}: the stack differs where two ways meet`);
    let changed = false;
    stack.forEach((p, d) => { if (first[t][d] !== p && first[t][d] !== `m${t}:${d}`) { first[t][d] = `m${t}:${d}`; changed = true; } });
    if (changed) work.push(t);
  };
  while (work.length) {
    const k = work.pop(), b = all[k], stack = [...first[k]];
    for (let i = b.start; i < b.end; i++) { const [pops, pushes] = effect(i); if (pops > stack.length) throw new Error(`${name}: the stack is empty at ${i}`); stack.length -= pops; if (pushes) stack.push(i); }
    for (const t of b.next) meet(t, stack);
    if (b.handler !== undefined) meet(b.handler, [...stack, `m${b.handler}:${stack.length}`]);
  }
  const live = all.map((b, k) => k).filter((k) => first[k]); // the blocks something reaches, in order
  const place = new Map(live.map((k, x) => [k, x]));

  const temps = []; const temp = () => { const t = "t" + temps.length; temps.push(t); return t; };
  const merges = new Set(); // depths that have a merge variable s<depth>
  const held = new Map(); // what an instruction left on the stack across blocks: its expression, stable
  const used = new Set(); // the locals that appear
  const local = (a) => { used.add(a); return "v" + a; };
  const cond = (e) => (e.ty === "b" ? e.t : `_tb(${e.t})`);
  const unwrap = (t) => { if (t[0] !== "(" || t[t.length - 1] !== ")") return t; let d = 0; for (let i = 0; i < t.length; i++) { if (t[i] === '"') { for (i++; t[i] !== '"'; i++) if (t[i] === "\\") i++; continue; } if (t[i] === "(") d++; else if (t[i] === ")" && --d === 0 && i < t.length - 1) return t; } return t.slice(1, -1); };

  const body = (k) => { // the code of block k: { lines, cond } with the stack left in place for the blocks after it
    const b = all[k], lines = [];
    const stack = first[k].map((p, d) => (p === `m${k}:${d}` ? (merges.add(d), { t: "s" + d, st: true, s: d, p }) : { ...held.get(p), p }));
    const settle = (e) => { // into a variable, unless it already is something that cannot change
      if (e.st) return;
      if (e.ref) throw new Error("a reference settles where it is made");
      const v = temp(); lines.push(`${v}=${unwrap(e.t)};`);
      e.t = v; e.st = true; e.reads = undefined; e.str = e.num = false;
    };
    const settleAll = (but) => { for (const e of stack) if (!e.st || (but !== undefined && e.reads === but)) { if (e.st) { e.st = false; } settle(e); } };
    const say = (text, storesLocal) => { settleAll(storesLocal); lines.push(text); };
    const pop = () => stack.pop();
    const popN = (c) => stack.splice(stack.length - c, c);
    const push = (i, t, ty = "", more) => { const e = { t, ty, p: i, ...more }; stack.push(e); if (t.length > 1500 && !e.st) { settleAll(); } };
    const simple = (e, below) => { if (e.st) return e; settleAll(); settle(e); return e; };
    let test = null;
    for (let i = b.start; i < b.end; i++) {
      const o = opAt(i), a = aAt(i), b2 = bAt(i);
      switch (o) {
        case "LoadConstant": { const c = constant(K[a]); push(i, c.t, c.ty, c); break; }
        case "LoadGlobal": push(i, `g${a}.v`); break;
        case "StoreGlobal": { const v = pop(); say(`g${a}.v=${unwrap(v.t)};`); break; }
        case "LoadLocal": if (cell.has(a)) push(i, `${local(a)}.v`); else push(i, local(a), "", { st: true, reads: a }); break;
        case "StoreLocal": { const v = pop(); if (cell.has(a)) say(`${local(a)}.v=${unwrap(v.t)};`); else say(`${local(a)}=${unwrap(v.t)};`, a); break; }
        case "CreateLocalReference": push(i, cell.has(a) ? `{g:()=>${local(a)}.v,s:x=>${local(a)}.v=x}` : `{g:()=>${local(a)},s:x=>${local(a)}=x}`, "", { st: true, ref: { read: cell.has(a) ? local(a) + ".v" : local(a), store: a, cell: cell.has(a) } }); break;
        case "CreateGlobalReference": push(i, `{g:()=>g${a}.v,s:x=>g${a}.v=x}`, "", { st: true, ref: { read: `g${a}.v` } }); break;
        case "CreateUpvalueReference": push(i, `{g:()=>cs[${a}].v,s:x=>cs[${a}].v=x}`, "", { st: true, ref: { read: `cs[${a}].v` } }); break;
        case "CreateObjectFieldReference": { const r = pop(); const v = fixed(r); push(i, `$or(${v},${a})`, "", { st: true, ref: { read: `${v}.f[${a}]` } }); break; }
        case "CreateIndexReference": { const [c, x] = popN(2); const cv = fixed(c, [x]), xv = fixed(x); push(i, `_xr(${cv},${xv})`, "", { st: true, ref: { read: `_gi(${cv},${xv})`, index: [cv, xv] } }); break; }
        case "LoadReference": { const r = pop(); if (r.ref) push(i, r.ref.read); else push(i, `${r.t}.g()`); break; }
        case "StoreReference": case "StoreReferenceDiscard": {
          const [r, v] = popN(2); let x = unwrap(v.t);
          if (o === "StoreReference" && !v.st) { settleAll(); const t = temp(); lines.push(`${t}=${x};`); x = t; v.t = t; v.st = true; v.reads = undefined; }
          const store = r.ref ? (r.ref.index ? `_si(${r.ref.index},${x});` : `${r.ref.read}=${x};`) : `${r.t}.s(${x});`;
          say(store, r.ref && r.ref.store !== undefined && !r.ref.cell ? r.ref.store : undefined);
          if (o === "StoreReference") stack.push({ ...v, p: i });
          break;
        }
        case "CheckType": case "CastType": {
          const e = stack[stack.length - 1], t = K[a]; e.p = i;
          if (t === "Float" || t === "Float?") { if (e.ty !== "f") { pop(); push(i, `_fa(${e.t})`); } break; }
          if (checked) { pop(); push(i, `_ck(${e.t},${constant(t).t},${o === "CastType"})`, e.ty); }
          const x = stack[stack.length - 1]; if (!x.ty && !x.st) x.ty = t === "String" ? "s" : t === "Int" ? "n" : t === "Bool" ? "b" : "";
          break;
        }
        case "TypeIs": { const v = pop(); push(i, typeTest(v.t, K[a]), "b"); break; }
        case "CopyValue": { const e = stack[stack.length - 1]; e.p = i; if (e.ty) break; pop(); push(i, `_sv(${e.t})`); break; }
        case "Duplicate": { const e = simple(stack[stack.length - 1]); stack.push({ ...e, p: i }); break; }
        case "Add": { const [x, y] = popN(2); if (x.ty === "s" && y.ty === "s") push(i, `(${x.t}+${y.t})`, "s"); else push(i, `_ad(${x.t},${y.t})`, x.ty === "s" || y.ty === "s" ? "s" : x.ty === "n" && y.ty === "n" ? "n" : ""); break; }
        case "Subtract": case "Multiply": case "Divide": case "Remainder": { const [x, y] = popN(2); push(i, `${{ Subtract: "_su", Multiply: "_mu", Divide: "_di", Remainder: "_re" }[o]}(${x.t},${y.t})`, x.ty === "n" && y.ty === "n" ? "n" : ""); break; }
        case "Negate": { const v = pop(); push(i, `_ne(${v.t})`, v.ty === "n" ? "n" : ""); break; }
        case "Not": { const v = pop(); push(i, `!${cond(v)}`, "b"); break; }
        case "Equal": case "NotEqual": {
          const [x, y] = popN(2), not = o === "NotEqual";
          const plain = (e) => e.str || e.ty === "0" || e.en || (e.ty === "b" && e.st && (e.t === "true" || e.t === "false"));
          if (plain(x) || plain(y) || (x.ty === "n" && y.ty === "n") || (x.ty === "s" && y.ty === "s")) push(i, `(${x.t}${not ? "!==" : "==="}${y.t})`, "b"); else push(i, `${not ? "!" : ""}_eq(${x.t},${y.t})`, "b");
          break;
        }
        case "Less": case "LessOrEqual": case "Greater": case "GreaterOrEqual": { const [x, y] = popN(2); const [s, h] = { Less: ["<", "_lt"], LessOrEqual: ["<=", "_le"], Greater: [">", "_gt"], GreaterOrEqual: [">=", "_ge"] }[o]; push(i, x.ty === "n" && y.ty === "n" ? `(${x.t}${s}${y.t})` : `${h}(${x.t},${y.t})`, "b"); break; }
        case "ToBoolean": { const v = pop(); push(i, cond(v), "b", v.ty === "b" ? { st: v.st, reads: v.reads } : undefined); break; }
        case "CallFlet": { const v = popN(b2); push(i, `f${a}(${v.map((e) => unwrap(e.t)).join(",")})`); if (M.funcs[a][2] !== b2) throw new Error(`${name}: a call of ${M.funcs[a][0]} with ${b2} arguments`); break; }
        case "CallObjectMethod": { const [r, ...v] = popN(b2 + 1); push(i, `${methodCall(K[a], b2)}(${[r, ...v].map((e) => unwrap(e.t)).join(",")})`); break; }
        case "CallNative": {
          const v = popN(b2), f = M.natives[a];
          if (f === "std.str") { if (v[0].str) push(i, v[0].t, "s", { st: true, str: true }); else push(i, `_st(${unwrap(v[0].t)})`, "s"); }
          else push(i, `${helper("n_" + f.replace(/\W/g, "_"), `const n_${f.replace(/\W/g, "_")}=NATIVE[${quote(f)}];`)}(${v.map((e) => unwrap(e.t)).join(",")})`);
          break;
        }
        case "CreateObject": push(i, `n${a}()`); break;
        case "CreateError": { const v = popN(a == 2 ? 2 : 1); push(i, `$er(${a == 2 ? v[0].t : '"FLET4000"'},${v[v.length - 1].t})`); break; }
        case "GetObjectField": { const r = pop(); push(i, `${r.t}.f[${a}]`); break; }
        case "SetObjectField": case "InitializeObjectField": { const [r, v] = popN(2); push(i, `(${r.t}.f[${a}]=${v.t})`, "", { set: true }); break; }
        case "CreateList": { const v = popN(a); push(i, `[${v.map((e) => unwrap(e.t)).join(",")}]`); break; }
        case "CreateMap": { const v = popN(2 * a); push(i, a ? `_mm(${v.map((e) => unwrap(e.t)).join(",")})` : "new Map"); break; }
        case "GetIndex": { const [c, x] = popN(2); push(i, `_gi(${unwrap(c.t)},${unwrap(x.t)})`); break; }
        case "SetIndex": { const [c, x, v] = popN(3); push(i, `_si(${unwrap(c.t)},${unwrap(x.t)},${unwrap(v.t)})`); break; }
        case "SliceList": { const [l, f, e, s] = popN(4); push(i, f.t === "null" && e.t === "null" && s.t === "null" ? `${l.t}.slice()` : `$ls(${l.t},${f.t},${e.t},${s.t})`); break; }
        case "GetIterationVersion": { const c = pop(); push(i, `_iv(${c.t})`); break; }
        case "GetIterationCount": { const [c, v] = popN(2); push(i, `_ic2(${c.t},${v.t})`, "n"); break; }
        case "GetIterationItem": { const [c, x, v] = popN(3); push(i, `_ii(${c.t},${x.t},${v.t})`); break; }
        case "GetIterationValue": { const [c, x, v] = popN(3); push(i, `${c.t}.get(${v.t}[${x.t}])`); break; }
        case "CheckRangeStep": { const e = stack[stack.length - 1]; if (e.num && e.t !== "0") break; simple(e); lines.push(`$rs(${e.t});`); break; }
        case "GetNativeProperty": { const r = pop(); if (K[a] === "length") push(i, r.ty === "s" ? `${r.t}.length` : `_len(${unwrap(r.t)})`, "n"); else push(i, `$mem(${r.t},${quote(K[a])},[],true)`); break; }
        case "CallNativeMethod": {
          const [r, ...v] = popN(b2 + 1), m = K[a], fast = `_${m}${b2}`;
          const strings = ["toLower", "toUpper", "trim", "replace", "substring", "join"], bools = ["contains", "containsKey", "startsWith", "endsWith"];
          push(i, FAST.has(fast) ? `${fast}(${[r, ...v].map((e) => unwrap(e.t)).join(",")})` : `$mem(${r.t},${quote(m)},[${v.map((e) => e.t).join(",")}],false)`, strings.includes(m) ? "s" : bools.includes(m) ? "b" : m === "indexOf" ? "n" : "");
          break;
        }
        case "Pop": { const e = pop(); if (!e.st && !/^[\w$.]+$/.test(e.t)) say(unwrap(e.t).replace(/^\{/, "({") + ";"); break; }
        case "MakeClosure": {
          const f = M.funcs[a], caps = f[5];
          if (caps.length === 0) push(i, "f" + a, "", { st: true });
          else { const args = Array.from({ length: f[2] }, (_, x) => "a" + x).join(","); push(i, `(c=>(${args})=>f${a}(c${args ? "," + args : ""}))([${caps.map(([kind, s]) => (kind === 0 ? local(s) : kind === 1 ? `cs[${s}]` : "g" + s)).join(",")}])`); }
          break;
        }
        case "LoadUpvalue": push(i, `cs[${a}].v`); break;
        case "StoreUpvalue": { const v = pop(); say(`cs[${a}].v=${unwrap(v.t)};`); break; }
        case "CallValue": { const [f, ...v] = popN(b2 + 1); push(i, `${/^[\w$.[\]()]+$/.test(f.t) ? f.t : `(${f.t})`}(${v.map((e) => unwrap(e.t)).join(",")})`); break; }
        case "FreshLocalCell": say(`${local(a)}={v:${local(a)}.v};`); break;
        case "FreshGlobalCell": say(`g${a}={v:g${a}.v};`); fresh.add(a); break;
        case "MakeEnum": { const c = payload(a, b2); const v = popN(c); if (c) push(i, `new $N(E[${a}],${b2},[${v.map((e) => unwrap(e.t)).join(",")}])`); else push(i, variant(a, b2), "", { st: true, en: true }); break; }
        case "IsEnumVariant": { const v = pop(); push(i, payload(a, b2) ? `_ev(${v.t},E[${a}],${b2})` : `(${v.t}===${variant(a, b2)})`, "b"); break; }
        case "GetEnumPayload": { const v = pop(); push(i, `${v.t}.v[${a}]`); break; }
        case "MakeRecord": { const v = popN(b2), fl = M.records[a][2]; push(i, `new $R(R[${a}],[${v.map((e, x) => (fl.includes(x) ? `_fa(${e.t})` : unwrap(e.t))).join(",")}])`); break; }
        case "CopyRecord": { const v = pop(); push(i, `_cr(${v.t})`); break; }
        case "GetRecordField": { const v = pop(); push(i, `_sv(${v.t}.v[${a}])`); break; }
        case "UpdateRecordField": { const [r, v] = popN(2); push(i, `$ru(${r.t},${a},${v.t})`); break; }
        case "CreateCollection": if (a !== 17 || b2 === 1) throw new Error(`${name}: a collection other than Set`); push(i, "$qz(0)"); break;
        case "Return": { const v = pop(); say(`return ${returnsFloat ? `_fa(${v.t})` : unwrap(v.t)};`); break; }
        case "Halt": say("return null;"); break;
        case "Throw": if (a == 1) say("throw new $Thr(CE.pop());"); else { const v = pop(); say(`throw _th(${v.t});`); } break;
        case "EnterTry": settleAll(); lines.push(`(H||(H=[])).push([${place.get(b.handler)},${quote(K[b2])}]);`); break;
        case "LeaveTry": say("H.pop();"); break;
        case "LeaveCatch": say("CE.pop();"); break;
        case "Jump": break;
        case "JumpIfFalse": test = pop(); break;
        default: throw new Error("translate.mjs: " + o);
      }
      function fixed(e, above = []) { // the text of a value read more than once: a variable or a constant
        if (e.st && !e.ref) { if (e.reads === undefined) return e.t; // a local may be stored to before the reference is used
          settleAll(); const v = temp(); lines.push(`${v}=${e.t};`); return v; }
        settleAll(); const v = temp(); lines.push(`${v}=${unwrap(e.t)};`); return v;
      }
    }
    // What stays on the stack for the blocks after this one.
    const after = [...b.next, ...(b.handler !== undefined ? [b.handler] : [])];
    const moves = [];
    stack.forEach((e, d) => {
      const merged = after.some((t) => first[t][d] === `m${t}:${d}`), kept = after.some((t) => first[t][d] !== `m${t}:${d}`);
      if (e.reads !== undefined) { e.st = false; e.reads = undefined; } // a local may change before it is used
      if (merged) merges.add(d);
      if (merged && !kept && !e.ref) { if (e.s !== d) moves.push([d, e]); return; }
      if (!e.st) settle(e);
      if (kept) held.set(e.p, e);
      if (merged && e.s !== d) moves.push([d, e]);
    });
    const names = moves.map(([d]) => new RegExp(`\\bs${d}\\b`));
    if (moves.some(([, e], x) => names.some((r, y) => y < x && r.test(e.t))) || (test && names.some((r) => r.test(test.t)))) for (const [, e] of moves) settle(e);
    if (test && moves.length === 0 && stack.some((e) => !e.st)) throw new Error(`${name}: something waits`);
    if (test && !test.st && moves.some(([, e]) => !e.st)) { /* the entries below the test are computed first: they are */ }
    for (const [d, e] of moves) { lines.push(`s${d}=${unwrap(e.t)};`); }
    return { lines, test: test && cond(test) };
  };

  // ---- The blocks, nested
  const last = (k) => opAt(all[k].end - 1);
  const structured = () => {
    const spans = []; // { kind, a, b, to }: positions 2x (before block x) and 2x+1 (after its code)
    const loops = new Map(), forward = new Map();
    live.forEach((k, x) => {
      for (const t of all[k].next) {
        const y = place.get(t);
        if (y <= x) loops.set(y, Math.max(loops.get(y) ?? 0, x + 1));
        else if (y > x + 1) (forward.get(y) ?? forward.set(y, []).get(y)).push(x);
      }
    });
    for (const [h, e] of loops) spans.push({ kind: "loop", a: 2 * h, b: 2 * e, to: h });
    for (const [t, from] of forward) {
      const only = from.length === 1 && last(live[from[0]]) === "JumpIfFalse" && place.get(all[live[from[0]]].next[1]) === t;
      spans.push(only ? { kind: "if", a: 2 * from[0] + 1, b: 2 * t, to: t, from: from[0] } : { kind: "block", a: 2 * Math.min(...from), b: 2 * t, to: t });
    }
    for (let again = true; again; ) {
      again = false;
      for (const x of spans) for (const y of spans) {
        if (!(x.a < y.a && y.a < x.b && x.b < y.b)) continue;
        if (y.kind === "loop") { if (x.kind !== "loop") return null; x.b = y.b; }
        else { y.kind = "block"; y.a = x.kind === "if" ? x.a - 1 : x.a; }
        again = true;
      }
    }
    const opens = new Map(), closes = new Map(), ifs = new Map();
    for (const s of spans) { (closes.get(s.b) ?? closes.set(s.b, []).get(s.b)).push(s); if (s.kind === "if") ifs.set(s.from, s); else (opens.get(s.a) ?? opens.set(s.a, []).get(s.a)).push(s); }
    for (const l of closes.values()) l.sort((x, y) => y.a - x.a || (x.kind === "loop" ? 1 : -1));
    for (const l of opens.values()) l.sort((x, y) => y.b - x.b || (x.kind === "loop" ? -1 : 1));
    const out = [], open = [];
    let falls = true;
    const close = (p) => { for (const s of closes.get(p) ?? []) { if (open.pop() !== s) throw new Error(`${name}: the blocks do not nest`); out.push(s.kind === "loop" && falls ? "break}" : "}"); falls = true; } }; // a jump comes to the end of each
    const go = (x, t) => { // from block x to block t
      const y = place.get(t);
      if (y === x + 1) return "";
      if (y <= x) { const s = open.findLast((q) => q.kind === "loop"); return s.to === y ? "continue;" : ((open.find((q) => q.kind === "loop" && q.to === y).used = true), `continue l${y};`); }
      const s = open.find((q) => q.kind === "block" && q.to === y); if (!s) throw new Error(`${name}: no block ends at ${y}`); return `break b${y};`;
    };
    live.forEach((k, x) => {
      close(2 * x);
      for (const s of opens.get(2 * x) ?? []) { open.push(s); out.push(s); }
      const { lines, test } = body(k);
      out.push(...lines);
      const next = all[k].next; falls = next.length > 0;
      if (test !== null) {
        const [yes, no] = next, s = ifs.get(x), t = unwrap(test);
        if (yes === no) out.push(t + ";");
        else if (s && s.kind === "if") { open.push(s); out.push(`if(${t}){`); }
        else { const jump = go(x, no); if (jump) out.push(`if(!${/^[\w$.]+\(.*\)$|^\(.*\)$|^[\w$.]+$/.test(test) && unwrap(test) !== test || /^[\w$]+$/.test(test) ? test : `(${t})`})${jump}`); else { const j2 = go(x, yes); if (j2) out.push(`if(${t})${j2}`); else out.push(t + ";"); } }
      } else if (next.length === 1) { const jump = go(x, next[0]); if (jump) { out.push(jump); falls = false; } }
    });
    close(2 * live.length);
    if (open.length) throw new Error(`${name}: a block stays open`);
    return out.map((s) => (typeof s === "string" ? s : s.kind === "loop" ? `${s.used ? `l${s.to}:` : ""}for(;;){` : `b${s.to}:{`)).join("");
  };
  const machine = () => { // a switch in a loop: for a function with a try
    const out = [];
    live.forEach((k, x) => {
      const caught = first[k].findIndex((p, d) => p === `m${k}:${d}` && all.some((b) => b.handler === k) && d === first[k].length - 1);
      if (caught >= 0 && all.some((b) => b.handler === k)) merges.add(caught);
      const { lines, test } = body(k), next = all[k].next;
      const to = (t) => (place.get(t) === x + 1 ? "" : `p=${place.get(t)};continue;`);
      out.push(`case ${x}:${caught >= 0 && all.some((b) => b.handler === k) ? `s${caught}=X;` : ""}${lines.join("")}`);
      if (test !== null) { const [yes, no] = next; out.push(`if(!(${unwrap(test)})){p=${place.get(no)};continue}${to(yes)}`); }
      else if (next.length === 1) out.push(to(next[0]));
    });
    return `let p=0,X=null,H=null,CE=[];for(;;)try{for(;;)switch(p){${out.join("")}}}catch(x){if(x&&x.uncaught)throw x;X=$te(x);let h=null;while(H&&H.length){const c=H.pop();if(_ca(X,c[1])){h=c;break}}if(!h)throw x;CE.push(X);p=h[0]}`;
  };
  let text = tries ? null : structured();
  if (text === null) { temps.length = 0; merges.clear(); held.clear(); if (!tries) machines.push(name); text = machine(); }
  const declared = [];
  for (const v of [...used].sort((x, y) => x - y)) if (v >= params) declared.push(cell.has(v) ? `v${v}={v:null}` : `v${v}=null`);
  for (const d of [...merges].sort((x, y) => x - y)) declared.push("s" + d);
  declared.push(...temps);
  const into = [...floats.filter((v) => used.has(v)).map((v) => `v${v}=_fa(v${v});`), ...[...cell].filter((v) => v < params && used.has(v)).map((v) => `v${v}={v:v${v}};`)].join("");
  return `${header(Array.from({ length: params }, (_, x) => "v" + x))}{${into}${declared.length ? `let ${declared.join(",")};` : ""}${text}}`;
}

// ---- The faster helpers, in front of those of the runtime. Each gives what the runtime's gives; the common case is first.
const FAST = new Set();
const fast = (name, text) => { FAST.add(name); return `const ${name}=${text};`; };
const HELPERS = [
  "const _max=9007199254740991;",
  "const _ad=(x,y)=>{if(typeof x==\"number\"&&typeof y==\"number\"){const r=x+y;if(r<=_max&&r>=-_max)return r}else if(typeof x==\"string\"&&typeof y==\"string\")return x+y;return $xa(\"+\",x,y)};",
  "const _su=(x,y)=>{if(typeof x==\"number\"&&typeof y==\"number\"){const r=x-y;if(r<=_max&&r>=-_max)return r}return $xa(\"-\",x,y)};",
  "const _mu=(x,y)=>{if(typeof x==\"number\"&&typeof y==\"number\"){const r=x*y;if(r<=_max&&r>=-_max)return r+0}return $xa(\"*\",x,y)};",
  "const _di=(x,y)=>typeof x==\"number\"&&typeof y==\"number\"&&y!==0?Math.trunc(x/y)+0:$xa(\"/\",x,y);",
  "const _re=(x,y)=>typeof x==\"number\"&&typeof y==\"number\"&&y!==0?x%y+0:$xa(\"%\",x,y);",
  "const _ne=x=>typeof x==\"number\"?0-x:$N0(x);",
  "const _lt=(x,y)=>typeof x==\"number\"&&typeof y==\"number\"?x<y:$cmp(x,y)<0;const _le=(x,y)=>typeof x==\"number\"&&typeof y==\"number\"?x<=y:$cmp(x,y)<=0;",
  "const _gt=(x,y)=>typeof x==\"number\"&&typeof y==\"number\"?x>y:$cmp(x,y)>0;const _ge=(x,y)=>typeof x==\"number\"&&typeof y==\"number\"?x>=y:$cmp(x,y)>=0;",
  "const _eq=(x,y)=>x===y||typeof x==\"object\"&&x!==null&&(typeof y==\"object\"||typeof y==\"number\")&&y!==null&&$xe(x,y)||typeof y==\"object\"&&y!==null&&typeof x==\"number\"&&$xe(x,y);",
  "const _tb=v=>v===true||v!==false&&$tb(v);",
  "const _fa=v=>typeof v==\"number\"||typeof v==\"bigint\"?new $F(Number(v)):v;",
  "const _nu=(v,f)=>v===null||f(v);",
  "const _ic=(v,t)=>v instanceof $O&&v.c.is.has(t);const _ie=(v,d)=>v instanceof $N&&v.d===d;const _ev=(v,d,k)=>v instanceof $N&&v.d===d&&v.k===k;",
  // A String is itself, whatever its length, as in a native program; the page runtime, like the C# machine, cuts one at 16 KB.
  "const _st=v=>typeof v==\"string\"?v:typeof v==\"number\"?\"\"+v:$Sh(v);",
  "const _sv=x=>x instanceof $O&&x.c.cp?new $O(x.c,x.f.map(_sv)):x;",
  "const _cr=r=>new $R(r.d,r.v.slice());",
  "const _th=v=>new $Thr(v&&(v.e===1||v instanceof $O)?v:$er(\"FLET4000\",$S(v)));",
  "const _ca=(v,t)=>t==\"Any\"||t==\"Any?\"||(t==\"Error\"?v.e===1||v instanceof $O&&$is(v,\"Error\"):$is(v,t));",
  // A Map's key: an enum value without a payload is one object, and an object is itself unless its class says otherwise.
  "const _kc=k=>k===null||typeof k!=\"object\"||k instanceof $N&&k.v.length===0||k instanceof $O&&!k.c.s&&!k.c.m.equals&&!k.c.m.hashCode?k:$kc(k);",
  "const _mm=(...l)=>{const m=new Map;for(let i=0;i<l.length;i+=2)m.set(_kc(l[i]),l[i+1]);return m};",
  "const _gi=(c,i)=>{if(Array.isArray(c)){if(i>=0&&i<c.length)return c[i];const j=$ix(c.length,i);return j<0?$E(\"FLET2501\",\"List index must be an Int within bounds.\"):c[j]}if(c instanceof Map){const k=_kc(i),v=c.get(k);return v!==undefined||c.has(k)?v:$E(\"FLET2502\",`Map does not contain key '${$Sh(i)}'.`)}return c instanceof $Q?QF.g(c,i):typeof c==\"string\"?c[$ix(c.length,i)]??$E(\"FLET2501\",\"String index must be an Int within bounds.\"):$gi(c,i)};",
  "const _si=(c,i,v)=>{if(Array.isArray(c)){const j=i>=0&&i<c.length?i:$ix(c.length,i);if(j<0)$E(\"FLET2501\",\"List index must be an Int within bounds.\");c[j]=v}else if(c instanceof Map)c.set(_kc(i),v);else if(c instanceof $Q)QF.w(c,i,v);else $si(c,i,v);return v};",
  "const _xr=(c,i)=>({g:()=>_gi(c,i),s:x=>_si(c,i,x)});",
  "const _iv=c=>Array.isArray(c)?0:c instanceof Map?[...c.keys()]:c instanceof $Q?$qs(c):$iv(c);const _ic2=(c,v)=>v===0?c.length:v.length;const _ii=(c,i,v)=>v===0?c[i]:v[i];",
  "const _len=o=>typeof o==\"string\"||Array.isArray(o)?o.length:$mem(o,\"length\",[],true);",
  fast("_add1", "(o,x)=>Array.isArray(o)?(o.push(x),null):$mem(o,\"add\",[x],false)"),
  fast("_contains1", "(o,x)=>typeof o==\"string\"?o.includes(x):Array.isArray(o)&&(typeof x==\"string\"||typeof x==\"boolean\")?o.includes(x):$mem(o,\"contains\",[x],false)"),
  fast("_containsKey1", "(o,k)=>o instanceof Map?o.has(_kc(k)):$mem(o,\"containsKey\",[k],false)"),
  fast("_get1", "(o,k)=>{if(o instanceof Map){const v=o.get(_kc(k));return v===undefined?null:v}return $mem(o,\"get\",[k],false)}"),
  fast("_set2", "(o,k,v)=>o instanceof Map?(o.set(_kc(k),v),v):$mem(o,\"set\",[k,v],false)"),
  fast("_remove1", "(o,k)=>o instanceof Map?o.delete(_kc(k)):$mem(o,\"remove\",[k],false)"),
  fast("_indexOf1", "(o,x)=>typeof o==\"string\"?o.indexOf(x):$mem(o,\"indexOf\",[x],false)"),
  fast("_startsWith1", "(o,x)=>o.startsWith(x)"), fast("_endsWith1", "(o,x)=>o.endsWith(x)"),
  fast("_substring2", "(o,a,l)=>a>=0&&l>=0&&a+l<=o.length?o.slice(a,a+l):$ss(o,a,l)"), fast("_substring1", "(o,a)=>a>=0&&a<=o.length?o.slice(a):$ss(o,a)"),
  fast("_toLower0", "o=>/[^\\0-\\x7f]/.test(o)?$sl(o):o.toLowerCase()"), fast("_toUpper0", "o=>/[^\\0-\\x7f]/.test(o)?$su(o):o.toUpperCase()"),
  fast("_trim0", "o=>$st(o)"), fast("_replace2", "(o,a,b)=>o.includes(a)||!a.length?$sr(o,a,b):o"),
  fast("_pop0", "o=>Array.isArray(o)&&o.length?o.pop():$mem(o,\"pop\",[],false)"), fast("_clear0", "o=>Array.isArray(o)?(o.length=0,null):$mem(o,\"clear\",[],false)"),
  fast("_join1", "(o,s)=>o.join(s)"), fast("_join0", "o=>o.join(\"\")"),
  ...(checked ? ["const _ck=(v,t,cast)=>{if(!$is(v,t)&&!(v===null&&t==\"Any\"))$E(cast?\"FLET2012\":\"FLET2005\",`Expected '${$dn(t)}', found '${$ty(v)}'.`);return v};"] : []),
];

// Functions of the module that the engine has a word for: the same answer, without the loop. By name and number of
// parameters; the build stops when one is not there, so that a change of the compiler is seen.
const WORDS = {
  // Lexing/TemplateId.flet: three 32-bit words, bit by bit, because Froglet has no bit operations.
  combineBits: [4, "(l,m,r,o)=>(o===1?l&m^~l&r:o===2?l&m^l&r^m&r:l^m^r)>>>0"],
  // Host/Chars.flet: the UTF-16 code units; half a pair alone is U+FFFD, as UTF-8 makes it.
  codeUnitsOf: [1, "s=>{const n=s.length,l=new Array(n);for(let i=0;i<n;i++){const c=s.charCodeAt(i);if(c<55296||c>57343){l[i]=c;continue}const d=s.charCodeAt(i+1);if(c<56320&&d>56319&&d<57344){l[i]=c;l[++i]=d}else l[i]=65533}return l}"],
  // Host/Ordinal.flet: Strings by their code units, which is what < does; a stable sort by such keys.
  compareOrdinal: [2, "(x,y)=>x===y?0:x<y?-1:1"],
  orderByOrdinal: [2, "(l,k)=>l.map(x=>[k(x),x]).sort((x,y)=>x[0]===y[0]?0:x[0]<y[0]?-1:1).map(x=>x[1])"],
};

// ---- The module
const machines = [], fresh = new Set();
// Foreign readers also define local helpers named combineBits, with a different signature.
const seen = new Map();
for (const [name, , arity] of M.funcs) {
  if (Object.hasOwn(WORDS, name) && WORDS[name][0] === arity) seen.set(name, (seen.get(name) ?? 0) + 1);
}
for (const w in WORDS) if (seen.get(w) !== 1) throw new Error(`translate.mjs: ${seen.get(w) ?? 0} functions match ${w}/${WORDS[w][0]}, one expected`);
// Functions that wait (async) have no translation. The command line has one, the loop of `frog check --watch`, which a page
// refuses before it is reached (cli/overlay.mjs): with --no-async they are left out, and calling one says so.
const waits = (entry) => { for (let i = entry; i < endOf.get(entry); i++) if (/Future/.test(opAt(i))) return true; return false; }, leftOut = [];
// Since b25255ad8 a function carries the numbers of its parameters' types and of its result's in `types` (-1: any value);
// before, the places of its Float parameters and whether it returns one.
const isFloat = (t) => t >= 0 && /^Float(32|64)?\??$/.test(M.types[t]);
const functions = M.funcs.map((f, x) => {
  const [name, entry, params, locals, cells, caps, parameterTypes, resultType] = f;
  // Older page modules list float slots. New modules store a type number per
  // parameter (and -1 for an untyped slot). A type number is not a local index.
  const floats = M.types ? parameterTypes.flatMap((t, i) => isFloat(t) ? [i] : []) : parameterTypes;
  const returnsFloat = M.types ? isFloat(resultType) : resultType;
  if (flags.includes("--no-async") && waits(entry)) { leftOut.push(name); return `function f${x}(){throw new Error(${quote(name + " waits, and a page has no such function")})}`; }
  if (Object.hasOwn(WORDS, name) && WORDS[name][0] === params) { return `const f${x}=${WORDS[name][1]};`; }
  const text = translate({ name, entry, end: endOf.get(entry), params, locals, cells, floats, returnsFloat, header: (v) => `function f${x}(${[...(caps.length ? ["cs"] : []), ...v].join(",")})` });
  return named ? `/* ${name} */${text}` : text;
});
const top = translate({ name: "(top)", entry: 0, end: entries[0] ?? n, params: 0, locals: M.topLocals, cells: [], floats: [], returnsFloat: 0, header: () => "function top()" });
// A struct nobody changes after it is made needs no copy: the fields of its class are only set by its own constructors.
const changed = new Set();
M.funcs.forEach((f) => { for (let i = f[1]; i < endOf.get(f[1]); i++) if (["CreateObjectFieldReference", "SetObjectField"].includes(opAt(i))) { const c = M.classes[bAt(i)]?.[0]; if (c && !f[0].startsWith(c + ".init")) changed.add(c); } });
const field = (d) => (d[2] === 1 ? "[]" : d[2] === 2 ? "new Map" : d[2] > 2 ? `$qz(${d[2] - 3})` : constant(d[1]).t);
const classes = M.classes.map((c) => `{n:${quote(c[0])},a:${JSON.stringify(c[1])},fn:${JSON.stringify(c[2].map((d) => d[0]))},m:{__proto__:null${Object.entries(c[3]).map(([k, f]) => `,${id(k) ?? quote(k)}:f${f}`).join("")}},s:${c[4]},cp:${c[4] && changed.has(c[0]) ? 1 : 0}}`);
const news = M.classes.map((c, x) => `const n${x}=()=>new $O(C[${x}],[${c[2].map(field).join(",")}]);`);
const called = (option("--call") ?? "pageAddFile,pageRemoveFile,pageCompile,pageAsk,pageKeepBodies,pageSystem").split(",").map((name) => { const f = M.funcs.findIndex((g) => g[0] === name); if (f < 0) throw new Error("translate.mjs: no function " + name); return `${name}:f${f}`; });

let runtime = readFileSync(runtimePath, "utf8");
const swap = (from, to) => { if (!runtime.includes(from)) throw new Error("translate.mjs: not in the runtime: " + from.slice(0, 80)); runtime = runtime.replace(from, () => to); };
swap("class $O{constructor(c){this.c=c;this.f=c.f();this.i=$O.n=($O.n||0)+1}}", "class $O{constructor(c,f){this.c=c;this.f=f;this.i=0}}");
swap("const $V=c=>{c.v=(c.v|0)+1};", "const $V=c=>{};"); // loops keep what they go through (_iv), so no version is counted
runtime = runtime.slice(0, runtime.indexOf("export function run(M){")); // the interpreter goes
const out = [
  "// The Froglet compiler, written in Froglet and translated to JavaScript by translate.mjs: do not edit.",
  runtime,
  ...(option("--host") ? [readFileSync(option("--host"), "utf8")] : []),
  ...HELPERS,
  `const E=${JSON.stringify(M.enums.map((e) => ({ n: e[0], k: e[1] })))};const _result=E.find(e=>e.n=="Result");if(_result)RESULT=_result;`,
  `const R=${JSON.stringify(M.records.map((r) => ({ n: r[0], f: r[1], fl: r[2], k: r[3] })))};`,
  ...[...texts].map(([t, v]) => `const ${v}=${quote(t)};`),
  ...[...enums].map(([v, [a, b]]) => `const ${v}=$ne(E[${a}],${b});`),
  ...helpers.values(),
  Array.from({ length: M.globals }, (_, x) => `${fresh.has(x) ? "let" : "const"} g${x}={v:null};`).join(""),
  ...functions,
  `const C=[${classes.join(",\n")}];for(const c of C)c.is=new Set([c.n,...c.a]);`,
  "TYPES=new Set([...C.flatMap(c=>[c.n,...c.a]),...E.map(e=>e.n)]);",
  ...news,
  top,
  "top();",
  `const calls={${called.join(",")}};`,
  "export const call=(name,...a)=>calls[name](...a);export const reset=()=>{top()};",
  "",
];
writeFileSync(outPath, out.join("\n"));
if (leftOut.length) console.log(`left out (async): ${leftOut.join(", ")}`);
console.log(`translated ${M.funcs.length} functions, ${n} instructions: ${out.join("\n").length} characters; ${M.funcs.filter((f) => { for (let i = f[1]; i < endOf.get(f[1]); i++) if (opAt(i) === "EnterTry") return true; }).length} with a try, ${machines.length} whose jumps do not nest${machines.length ? ": " + machines.slice(0, 5).join(", ") : ""}`);
