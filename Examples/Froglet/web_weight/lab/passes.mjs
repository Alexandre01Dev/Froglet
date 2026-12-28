import { CONST_A, JUMPS } from "./ir.mjs";
const all = (P) => [P.top, ...P.funcs];
export const count = (P) => all(P).reduce((n, f) => n + f.code.length, 0);
const ends = new Set(["Return", "Throw", "Halt"]);
const drop = (f, keep) => { // keeps the instructions whose place says so; a jump to a dropped one goes to the next kept
  const at = new Int32Array(f.code.length + 1); let n = 0; for (let i = 0; i < f.code.length; i++) { at[i] = n; if (keep[i]) n++; } at[f.code.length] = n;
  f.code = f.code.flatMap((c, i) => keep[i] ? [JUMPS.has(c.o) ? { ...c, a: at[c.a] } : c] : []);
};
/** Instructions no path reaches, jumps to a jump, jumps to the next instruction. */
export function dead(P) {
  for (const f of all(P)) for (;;) {
    const c = f.code, n = c.length; for (const x of c) if (JUMPS.has(x.o)) for (let k = 0; k < 9 && c[x.a]?.o === "Jump" && c[x.a].a !== x.a; k++) x.a = c[x.a].a;
    const seen = new Uint8Array(n), work = [0]; while (work.length) { let i = work.pop(); while (i < n && !seen[i]) { seen[i] = 1; const x = c[i]; if (x.o === "Jump") { i = x.a; continue; } if (x.o === "JumpIfFalse" || x.o === "EnterTry") work.push(x.a); if (ends.has(x.o)) break; i++; } }
    let next = new Int32Array(n + 1); next[n] = n; for (let i = n - 1; i >= 0; i--) next[i] = seen[i] ? i : next[i + 1];
    for (let i = 0; i < n; i++) if (seen[i] && c[i].o === "Jump" && c[i].a > i && next[i + 1] === c[i].a) seen[i] = 0;
    if (seen.every((s) => s)) break; drop(f, seen);
  }
  return P;
}
/** CopyValue copies a struct: a program without one has nothing to copy. A new cell for a turn of a loop is needed in a loop. */
export function copies(P) {
  const structs = P.M.classes.some((c) => c[4]);
  for (const f of all(P)) {
    const last = new Int32Array(f.code.length + 1).fill(-1); f.code.forEach((x, i) => { if (JUMPS.has(x.o) && x.a <= i) for (let k = x.a; k <= i; k++) last[k] = i; });
    const keep = f.code.map((x, i) => (x.o === "CopyValue" ? structs : x.o === "FreshLocalCell" || x.o === "FreshGlobalCell" ? last[i] >= 0 : true)); if (keep.some((k) => !k)) drop(f, keep);
  }
  return P;
}
/** Checks that cannot fail: of a constant, of what another check, a typed function or a constructor has just made. */
export function checks(P) {
  const { M } = P, K = M.consts, types = M.types ?? [], base = (t) => t.replace(/\?$/, "");
  const ofConst = (v) => v === null ? "null" : typeof v === "string" ? "String" : typeof v === "boolean" ? "Bool" : typeof v === "number" ? "Int" : v.F !== undefined ? "Float" : v.I !== undefined ? "Int" : null;
  // Does a value known as `have` pass the check of `want` unchanged?
  const passes = (have, want) => have !== null && (have === want || want === "Any" && have !== "null" || (have === "null" && /\?$/.test(want)) || (have + "?" === want));
  let gone = 0;
  for (const f of all(P)) {
    const c = f.code, n = c.length, IN = new Array(n); // what is known of the locals and of the stack in front of each instruction
    const cell = new Set(f.cells); const start = { l: Array.from({ length: f.locals }, (_, i) => i < f.params && !cell.has(i) && f.pt[i] >= 0 && f.pt[i] !== undefined ? types[f.pt[i]] : null), s: [] };
    const join = (i, st) => { const old = IN[i]; if (!old) { IN[i] = { l: st.l.slice(), s: st.s.slice() }; return true; } let ch = false; for (const k of ["l", "s"]) for (let j = 0; j < old[k].length; j++) if (old[k][j] !== null && old[k][j] !== st[k][j]) { old[k][j] = null; ch = true; } return ch; };
    const work = [0]; join(0, start);
    const step = (i, st) => { const x = c[i], s = st.s, pop = (k = 1) => { for (let j = 0; j < k; j++) s.pop(); }, push = (t) => s.push(t);
      switch (x.o) {
        case "LoadConstant": push(ofConst(K[x.a])); break;
        case "LoadGlobal": case "LoadUpvalue": push(null); break;
        case "LoadLocal": push(cell.has(x.a) ? null : st.l[x.a]); break;
        case "StoreLocal": { const t = s.pop(); if (!cell.has(x.a)) st.l[x.a] = t; break; }
        case "StoreGlobal": case "StoreUpvalue": pop(); break;
        case "CreateLocalReference": st.l[x.a] = null; f.refs = (f.refs ?? new Set()).add(x.a); push(null); break;
        case "CreateGlobalReference": case "CreateUpvalueReference": push(null); break;
        case "CreateObjectFieldReference": case "CreateNativePropertyReference": case "LoadReference": pop(); push(null); break;
        case "CreateIndexReference": pop(2); push(null); break;
        case "StoreReference": { const t = s.pop(); pop(); push(t); break; } case "StoreReferenceDiscard": pop(2); break;
        case "CheckType": case "CastType": pop(); push(K[x.a]); break;
        case "TypeIs": case "Not": case "ToBoolean": case "IsEnumVariant": pop(); push("Bool"); break;
        case "CopyValue": break;
        case "Duplicate": push(s[s.length - 1]); break;
        case "Add": case "Subtract": case "Multiply": case "Divide": case "Remainder": { const b = s.pop(), a = s.pop(); push(x.o === "Add" && a === "String" && b === "String" ? "String" : a === "Int" && b === "Int" ? "Int" : a === "Float" && (b === "Float" || b === "Int") || a === "Int" && b === "Float" ? "Float" : null); break; }
        case "Negate": { const a = s.pop(); push(a === "Int" || a === "Float" ? a : null); break; }
        case "Equal": case "NotEqual": case "Less": case "LessOrEqual": case "Greater": case "GreaterOrEqual": pop(2); push("Bool"); break;
        case "Jump": break; case "JumpIfFalse": pop(); break;
        case "CallFlet": { pop(x.b); const r = P.funcs[x.a].rt; push(r >= 0 ? types[r] : null); break; }
        case "CallObjectMethod": case "CallNativeMethod": pop(x.b + 1); push(null); break;
        case "CallNative": pop(x.b); push(M.natives[x.a] === "std.str" ? "String" : null); break;
        case "CreateObject": push(M.classes[x.a][0]); break; case "CreateError": pop(x.a === 2 ? 2 : 1); push("Error"); break;
        case "GetObjectField": case "GetNativeProperty": case "GetRecordField": case "GetEnumPayload": pop(); push(null); break;
        case "SetObjectField": case "InitializeObjectField": pop(2); push(null); break;
        case "CreateList": pop(x.a); push(null); break; case "CreateMap": pop(2 * x.a); push(null); break;
        case "GetIndex": pop(2); push(null); break; case "SetIndex": pop(3); push(null); break; case "SliceList": pop(4); push(null); break;
        case "GetIterationVersion": pop(); push(null); break; case "GetIterationCount": pop(2); push("Int"); break; case "GetIterationItem": case "GetIterationValue": pop(3); push(null); break;
        case "CheckRangeStep": case "FreshLocalCell": case "FreshGlobalCell": case "LeaveTry": case "LeaveCatch": case "EnterTry": break;
        case "Pop": pop(); break; case "MakeClosure": push(null); break; case "CallValue": pop(x.b + 1); push(null); break;
        case "MakeEnum": pop(M.enums[x.a][2][x.b]); push(M.enums[x.a][0]); break;
        case "MakeRecord": pop(x.b); push(M.records[x.a][0]); break; case "CopyRecord": break; case "UpdateRecordField": { pop(); break; }
        case "CreateCollection": if (x.b === 1) pop(); push(null); break; case "CreateFuture": push(null); break; case "CompleteFuture": pop(2); break; case "CompletedFuture": pop(); push(null); break; case "FutureThen": pop(2); break;
        case "Return": case "Throw": case "Halt": break; default: throw new Error("checks: " + x.o); } };
    while (work.length) { const i = work.pop(); if (i >= n) continue; const st = { l: IN[i].l.slice(), s: IN[i].s.slice() }, x = c[i];
      if (x.o === "EnterTry") { const h = { l: st.l.map(() => null), s: [...st.s.map(() => null), null] }; if (join(x.a, h)) work.push(x.a); }
      step(i, st); if (ends.has(x.o)) continue; if (x.o === "Jump") { if (join(x.a, st)) work.push(x.a); continue; } if (x.o === "JumpIfFalse") if (join(x.a, st)) work.push(x.a); if (join(i + 1, st)) work.push(i + 1); }
    if (f.refs) continue; // a local that a reference may change: left alone
    const keep = c.map((x, i) => !(IN[i] && x.o === "CheckType" && passes(IN[i].s[IN[i].s.length - 1], K[x.a]))); gone += keep.filter((k) => !k).length; if (keep.some((k) => !k)) drop(f, keep);
  }
  P.checksGone = gone; return P;
}
/** `StoreLocal x; LoadLocal x` where nothing else reads x: the value stays on the stack. */
export function stores(P) {
  let gone = 0;
  for (const f of all(P)) { const cell = new Set(f.cells), reads = new Map(), target = new Set(); for (const x of f.code) { if (JUMPS.has(x.o)) target.add(x.a); if (x.o === "LoadLocal") reads.set(x.a, (reads.get(x.a) ?? 0) + 1); if (x.o === "CreateLocalReference" || x.o === "FreshLocalCell") cell.add(x.a); } for (const [k, s] of f.code.flatMap((x) => x.o === "MakeClosure" ? P.funcs[x.a].caps : [])) if (k === 0) cell.add(s);
    const keep = f.code.map(() => true); for (let i = 0; i + 1 < f.code.length; i++) { const x = f.code[i], y = f.code[i + 1]; if (x.o === "StoreLocal" && y.o === "LoadLocal" && x.a === y.a && !cell.has(x.a) && reads.get(x.a) === 1 && !target.has(i + 1)) { keep[i] = keep[i + 1] = false; gone += 2; i++; } }
    if (keep.some((k) => !k)) drop(f, keep); }
  P.storesGone = gone; return P;
}
const used = (P) => { const s = new Set([P.M.app, P.M.start, ...(P.M.errors ?? [])].filter((x) => x >= 0)), closures = new Set(); for (const f of all(P)) for (const x of f.code) { if (x.o === "CallFlet") s.add(x.a); if (x.o === "MakeClosure") { s.add(x.a); closures.add(x.a); } } for (const c of P.M.classes) for (const id of Object.values(c[3])) s.add(id); return { s, closures }; };
const renumber = (P, to) => { // to[f] = the function that stands for f, or -1
  const kept = P.funcs.flatMap((f, i) => to[i] === i ? [i] : []), at = new Map(kept.map((i, k) => [i, k])), id = (i) => i < 0 ? i : at.get(to[i]);
  for (const f of all(P)) for (const x of f.code) if (x.o === "CallFlet" || x.o === "MakeClosure") x.a = id(x.a);
  P.funcs = kept.map((i) => P.funcs[i]); P.M = { ...P.M, app: id(P.M.app), start: id(P.M.start), classes: P.M.classes.map((c) => [c[0], c[1], c[2], Object.fromEntries(Object.entries(c[3]).map(([k, f]) => [k, id(f)])), c[4]]) }; if (P.M.errors) P.M.errors = P.M.errors.map(id);
};
/** A function that only answers a constant: its calls load the constant (kept for `call` when exported: see `exported`). */
export function constants(P, exported = new Set()) {
  const { closures } = used(P); let gone = 0; const value = P.funcs.map((f, i) => f.params === 0 && f.code.length === 2 && f.code[0].o === "LoadConstant" && f.code[1].o === "Return" ? f.code[0].a : null);
  for (const f of all(P)) for (const x of f.code) if (x.o === "CallFlet" && value[x.a] !== null) { x.o = "LoadConstant"; x.a = value[x.a]; x.b = 0; }
  const { s } = used(P); const to = P.funcs.map((f, i) => { if (!s.has(i) && !exported.has(f.name)) { gone++; return -1; } return i; }); renumber(P, to); P.constantsGone = gone; return P;
}
/** Functions that are the same one: same code, same counts, same types, and no name an error could say. */
export function merge(P) {
  const { closures } = used(P); let gone = 0;
  for (;;) { const by = new Map(), to = P.funcs.map((f, i) => i); let some = 0; P.funcs.forEach((f, i) => { const says = f.rt >= 0 || f.pt.some((t) => t >= 0); const key = JSON.stringify([says ? f.name : "", f.params, f.locals, f.cells, f.caps, f.pt, f.rt, f.code]); if (by.has(key) && !closures.has(i)) { to[i] = by.get(key); some++; } else if (!by.has(key)) by.set(key, i); });
    if (!some) break; gone += some; const c2 = to; renumber(P, c2); closures.clear(); for (const f of all(P)) for (const x of f.code) if (x.o === "MakeClosure") closures.add(x.a); }
  P.merged = gone; return P;
}
