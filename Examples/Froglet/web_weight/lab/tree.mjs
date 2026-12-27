// tree.mjs: the instructions of one function as a tree of statements and expressions (a prototype, to weigh the other form a
// page can take: JavaScript written by the compiler instead of numbers for a machine).
//
// The operand stack disappears: what an instruction pushes is an expression, used where it is popped. The jumps nest again,
// because they come from structured source: loops, blocks and ifs are found from the dominators of the blocks. What cannot be
// told (a function whose jumps do not nest) is thrown as an error.
//
// Expressions are {k, c, ...}; `c` says what may stand between where one is made and where it is used:
//   0 a constant   1 reads variables of its own function   2 reads what a call may change   3 does something, or may fail
import { JUMPS } from "./ir.mjs";
import { passes } from "./types.mjs";

export const NIL = { k: "lit", t: "null", v: null, c: 0 };
const top = (...n) => n.reduce((m, x) => Math.max(m, x.c), 0);
export const lit = (v) => (v === null ? NIL : { k: "lit", t: typeof v === "string" ? JSON.stringify(v).replace(/\u2028/g, "\\u2028").replace(/\u2029/g, "\\u2029") : String(v), v, c: 0, ty: typeof v === "string" ? "String" : typeof v === "boolean" ? "Bool" : "Int" });
export const read = (v) => ({ k: "var", v, c: v.shared ? 2 : 1 });
export const set = (v, e) => ({ k: "set", v, e, c: 3 });
export const bin = (o, l, r, c = 0) => ({ k: "bin", o, l, r, c: Math.max(c, top(l, r)) });
export const not = (e) => (e.k === "un" && e.o === "!" && e.e.bool ? e.e : e.k === "bin" && { "===": 1, "!==": 1, "<": 0 }[e.o] ? { ...e, o: e.o === "===" ? "!==" : "===" } : e.k === "lit" ? lit(!e.v) : { k: "un", o: "!", e, c: e.c, bool: true });
export const call = (f, a, c = 3) => ({ k: "call", f, a, c: typeof f === "string" ? Math.max(c, top(...a)) : Math.max(c, f.c, top(...a)) });
/** A piece of text with expressions in it: strings, and [expression, the least precedence it may have there]. */
export const js = (p, c, ...t) => ({ k: "js", p, t, c: Math.max(c, ...t.map((x) => (Array.isArray(x) ? x[0].c : 0))) });
const BOOLS = new Set(["===", "!==", "<", "<=", ">", ">=", "=="]);
export const isBool = (e) => e.bool === true || (e.k === "bin" && BOOLS.has(e.o)) || (e.k === "un" && e.o === "!") || (e.k === "lit" && typeof e.v === "boolean") || (e.k === "bin" && (e.o === "&&" || e.o === "||") && isBool(e.l) && isBool(e.r)) || (e.k === "cond" && isBool(e.a) && isBool(e.b));

/** Every expression right under one, in the order JavaScript computes them; `maybe` for those it may leave out. */
export function* under(e) {
    switch (e.k) {
        case "set": yield [e, "e"]; break;
        case "un": yield [e, "e"]; break;
        case "bin": yield [e, "l"]; yield [e, "r", e.o === "&&" || e.o === "||" || e.o === "??"]; break;
        case "cond": yield [e, "q"]; yield [e, "a", true]; yield [e, "b", true]; break;
        case "call": if (typeof e.f !== "string") yield [e, "f"]; for (let i = 0; i < e.a.length; i++) yield [e.a, i]; break;
        case "js": for (const t of e.t) if (Array.isArray(t)) yield [t, 0]; break;
        case "arr": for (let i = 0; i < e.a.length; i++) yield [e.a, i]; break;
        case "seq": for (let i = 0; i < e.a.length; i++) yield [e.a, i]; break;
        default: break; // lit, var, fn
    }
}

const NUM = new Set(["Int", "Float"]), PLAIN = new Set(["String", "Int", "Bool", "Null", "Element", "Text", "Document", "Window", "DocumentFragment", "Event"]);
const base = (t) => (t ?? "").replace(/\?$/, "");
const PUSH = new Set(["LoadGlobal", "LoadLocal", "LoadUpvalue", "CallFlet", "CallObjectMethod", "CallNativeMethod", "GetNativeProperty", "CallNative", "CallValue", "GetObjectField", "GetRecordField", "GetEnumPayload", "GetIndex", "Equal", "NotEqual", "Less", "Not", "ToBoolean", "Add", "Subtract", "GetIterationCount", "GetIterationItem", "GetIterationValue"]);

/** f: a function of ir.mjs with IN (types.mjs). X: what stands for the runtime and the module (js.mjs). Gives {body, vars, params}. */
export function tree(f, X) {
    const { M } = X.P, K = M.consts, code = f.code, n = code.length;
    // ---- Blocks
    const cuts = new Set([0]);
    code.forEach((x, i) => { if (JUMPS.has(x.o)) { cuts.add(x.a); cuts.add(i + 1); } else if (x.o === "Return" || x.o === "Throw" || x.o === "Halt" || x.o === "LeaveTry") cuts.add(i + 1); });
    const starts = [...cuts].filter((c) => c < n).sort((a, b) => a - b), at = new Map(starts.map((s, k) => [s, k]));
    const B = starts.map((s, k) => ({ id: k, s, e: starts[k + 1] ?? n, next: [], pred: [] }));
    for (const b of B) {
        const x = code[b.e - 1], fall = at.get(b.e);
        b.end = x.o;
        b.next = x.o === "Jump" ? [at.get(x.a)] : x.o === "JumpIfFalse" ? (x.known === true ? [fall] : x.known === false ? [at.get(x.a)] : [fall, at.get(x.a)]) : x.o === "Return" || x.o === "Throw" || x.o === "Halt" ? [] : x.o === "EnterTry" ? [fall, at.get(x.a)] : [fall];
        if (x.o === "EnterTry") b.type = K[x.b];
        if (b.next.some((t) => t === undefined)) b.next = b.next.filter((t) => t !== undefined);
    }
    // Reverse postorder, and how deep in tries each block is.
    const order = [], state = new Array(B.length).fill(0), depth = new Array(B.length); depth[0] = 0;
    // What comes later in the program is visited first, so that the order found is the program's own.
    const visit = (k) => { state[k] = 1; const b = B[k]; b.next.forEach((t, j) => { depth[t] ??= depth[k] + (b.end === "EnterTry" ? (j === 0 ? 1 : 0) : b.end === "LeaveTry" ? -1 : 0); }); for (const t of [...b.next].sort((x, y) => y - x)) if (!state[t]) visit(t); order.push(k); };
    visit(0); order.reverse();
    const rank = new Map(order.map((k, i) => [k, i]));
    for (const k of order) for (const t of B[k].next) B[t].pred.push(k);
    // Dominators (Cooper, Harvey, Kennedy).
    const idom = new Map([[0, 0]]);
    const meet = (a, b) => { while (a !== b) { while (rank.get(a) > rank.get(b)) a = idom.get(a); while (rank.get(b) > rank.get(a)) b = idom.get(b); } return a; };
    for (let ch = true; ch; ) { ch = false; for (const k of order.slice(1)) { let d; for (const p of B[k].pred) if (idom.has(p)) d = d === undefined ? p : meet(p, d); if (idom.get(k) !== d) { idom.set(k, d); ch = true; } } }
    const under_ = (a, b) => { for (; ; ) { if (a === b) return true; if (b === 0) return false; b = idom.get(b); } }; // a dominates b
    for (const k of order) for (const t of B[k].next) if (rank.get(t) <= rank.get(k)) { if (!under_(t, k)) throw new Error("jumps that do not nest"); B[t].loop = true; }
    const forward = (k) => B[k].pred.filter((p) => rank.get(p) < rank.get(k));
    const children = new Map(order.map((k) => [k, []]));
    for (const k of order.slice(1)) {
        const b = B[k], from = forward(k);
        // After a try: outside of it, so placed where the try stands.
        const leaves = from.some((p) => B[p].end === "LeaveTry" && depth[p] > depth[k]);
        b.merge = from.length > 1 || leaves;
        let d = idom.get(k);
        if (b.merge) while (depth[d] > depth[k]) d = idom.get(d);
        if (b.merge) children.get(d).push(k);
    }

    // ---- Variables
    const cells = new Set(f.cells), locals = [], fresh = new Set(code.filter((x) => x.o === "FreshLocalCell").map((x) => x.a));
    const local = (i) => (locals[i] ??= { of: f, slot: i, param: i < f.params, shared: cells.has(i), fresh: fresh.has(i), local: true });
    for (let i = 0; i < f.params; i++) local(i);
    f.vars = locals; f.local = local;
    const temps = [], temp = () => { const v = { of: f, temp: true, n: temps.length }; temps.push(v); return v; };
    const upvalue = (i) => { for (let g = f, u = i; ; ) { const [kind, slot] = g.caps[u]; if (kind === 0) return g.parent.local(slot); if (kind !== 1) return X.global(slot); g = g.parent; u = slot; } };

    // ---- One block as statements, with the stack it is given and the stack it leaves
    const text = (e, t) => X.text(e, t);
    const truth = (e, t) => (isBool(e) || t === "Bool" ? e : X.truth(e, t));
    function run(b, stack) {
        const out = [], popRef = () => stack.pop(), pop = () => { const e = stack.pop(); return e?.k === "ref" ? X.reference(e) : e; };
        const reads = (e, v) => { if (e.k === "var") return e.v === v; for (const [o, i] of under(e)) if (reads(o[i], v)) return true; return false; };
        // Something happens now: what waits on the stack and could see it is computed first.
        const before = (v) => {
            let last = -1;
            stack.forEach((e, i) => { if (e.k === "ref") { return; } if (v ? reads(e, v) || (v.shared && e.c >= 2) || e.c === 3 : e.c >= 2) last = i; });
            for (let i = 0; i <= last; i++) { const e = stack[i]; if (e.k !== "ref" && (e.c >= 2 || (v && reads(e, v)))) { const t = temp(); out.push({ s: "do", e: set(t, e) }); stack[i] = { ...read(t), bool: isBool(e) }; } }
        };
        const doit = (e) => { before(e.k === "set" && e.e.c < 3 ? e.v : null); out.push({ s: "do", e }); };
        // What the instruction before left on the stack, when it can only be one value: that value.
        const settle = (i) => {
            const e = stack[stack.length - 1]; if (i === b.s || !e || e.k === "ref" || e.k === "lit" || !X.P.flow || !PUSH.has(code[i - 1].o)) return;
            const known = X.P.flow.constant(f.sets[i]?.s.at(-1)); if (!known || (typeof known.v === "string" && known.v.length > 1)) return;
            stack[stack.length - 1] = e.c === 3 ? { k: "seq", a: [e, lit(known.v)], c: 3 } : lit(known.v);
        };
        const steady = (e) => { if (e.c <= 1 && (e.k === "lit" || e.k === "var")) return e; before(null); const t = temp(); out.push({ s: "do", e: set(t, e) }); return read(t); };
        const refer = (r) => (r.kind === "var" ? read(r.v) : r.kind === "field" ? X.getField(r.o, r.i, r.b, r.of) : r.kind === "index" ? X.index(r.o, r.i, r.t, r.ti) : js(18, 2, [r.o, 18], `[${JSON.stringify(r.i)}]`));
        const assign = (r, e, v) => (r.kind === "var" ? set(r.v, e) : r.kind === "field" ? X.setField(r.o, r.i, r.b, e, r.of, v) : r.kind === "index" ? X.setIndex(r.o, r.i, e, r.t, r.ti, r.of) : js(2, 3, [r.o, 18], `[${JSON.stringify(r.i)}]=`, [e, 2]));
        for (let i = b.s; i < b.e; i++) {
            settle(i);
            const { o, a, b: y } = code[i], T = f.IN[i]?.s ?? [], ty = (d) => T[T.length - 1 - d];
            X.at = [f, i]; X.temp = temp;
            const args = (k) => stack.splice(stack.length - k, k).map((e) => (e.k === "ref" ? X.reference(e) : e));
            switch (o) {
                case "LoadConstant": stack.push(X.constant(a)); break;
                case "LoadGlobal": stack.push(read(X.global(a))); break;
                case "StoreGlobal": { const e = pop(); doit(set(X.global(a), e)); break; }
                case "LoadLocal": stack.push(read(local(a))); break;
                case "StoreLocal": { const e = pop(); doit(set(local(a), e)); break; }
                case "LoadUpvalue": stack.push(read(upvalue(a))); break;
                case "StoreUpvalue": { const e = pop(); doit(set(upvalue(a), e)); break; }
                case "CreateLocalReference": stack.push({ k: "ref", kind: "var", v: local(a), c: 0 }); break;
                case "CreateGlobalReference": stack.push({ k: "ref", kind: "var", v: X.global(a), c: 0 }); break;
                case "CreateUpvalueReference": stack.push({ k: "ref", kind: "var", v: upvalue(a), c: 0 }); break;
                case "CreateObjectFieldReference": stack.push({ k: "ref", kind: "field", o: steady(pop()), i: a, b: y, of: f.sets?.[i]?.s.at(-1), c: 0 }); break;
                case "CreateNativePropertyReference": stack.push({ k: "ref", kind: "prop", o: steady(pop()), i: K[a], c: 0 }); break;
                case "CreateIndexReference": { const t = ty(1), ti = ty(0), j = pop(), c = pop(); let c2, j2; if (j.c <= 1 && (j.k === "lit" || j.k === "var")) { c2 = steady(c); j2 = j; } else { stack.push(c); before(null); const t2 = temp(); if (stack[stack.length - 1].k !== "var") { out.push({ s: "do", e: set(t2, pop()) }); c2 = read(t2); } else c2 = pop(); j2 = steady(j); } stack.push({ k: "ref", kind: "index", o: c2, i: j2, t, ti, of: f.sets?.[i]?.s.at(-2), c: 0 }); break; }
                case "LoadReference": { const r = popRef(); stack.push(r.k === "ref" ? refer(r) : js(18, 3, [r, 18], ".g()")); break; }
                case "StoreReference": { const e = pop(), r = popRef(); before(null); const v = steady(e); out.push({ s: "do", e: r.k === "ref" ? assign(r, v, f.sets?.[i]?.s.at(-1)) : js(18, 3, [r, 18], ".s(", [v, 2], ")") }); stack.push(v); break; }
                case "StoreReferenceDiscard": { const e = pop(), r = popRef(); doit(r.k === "ref" ? assign(r, e, f.sets?.[i]?.s.at(-1)) : js(18, 3, [r, 18], ".s(", [e, 2], ")")); break; }
                case "CheckType": { const e = pop(); stack.push(passes(ty(0), K[a]) ? e : X.check(e, K[a], ty(0))); break; }
                case "CastType": { const e = pop(); stack.push(passes(ty(0), K[a]) ? e : X.cast(e, K[a], ty(0))); break; }
                case "TypeIs": stack.push({ ...X.is(pop(), K[a], ty(0)), bool: true }); break;
                case "CopyValue": stack.push(X.copy(pop(), ty(0))); break;
                case "Duplicate": { const e = popRef(); if (e.k === "ref") { stack.push(e, e); break; } const v = steady(e); stack.push(v, v); break; }
                case "Add": case "Subtract": case "Multiply": case "Divide": case "Remainder": { const r = pop(), l = pop(); stack.push(X.arithmetic({ Add: "+", Subtract: "-", Multiply: "*", Divide: "/", Remainder: "%" }[o], l, r, ty(1), ty(0))); break; }
                case "Negate": { const e = pop(); stack.push(X.negate(e, ty(0))); break; }
                case "Not": stack.push(not(truth(pop(), ty(0)))); break;
                case "ToBoolean": stack.push(truth(pop(), ty(0))); break;
                case "Equal": case "NotEqual": { const r = pop(), l = pop(), e = X.equal(l, r, ty(1), ty(0)); stack.push(o === "Equal" ? e : not(e)); break; }
                case "Less": case "LessOrEqual": case "Greater": case "GreaterOrEqual": { const r = pop(), l = pop(); stack.push(X.order({ Less: "<", LessOrEqual: "<=", Greater: ">", GreaterOrEqual: ">=" }[o], l, r, ty(1), ty(0))); break; }
                case "Jump": break;
                case "JumpIfFalse": if (code[i].known !== undefined) { const e = pop(); if (e.c === 3) doit(e); break; } { b.test = truth(pop(), ty(0)); stack.forEach((e, j) => { if (e.k === "ref" || e.k === "lit" || e.k === "var" && e.c <= 1) return; const t = temp(); out.push({ s: "do", e: set(t, e) }); stack[j] = { ...read(t), bool: isBool(e) }; }); break; }
                case "CallFlet": { const v = args(y); stack.push(X.callFunction(a, v, T.slice(T.length - y), code[i + 1]?.o === "Pop")); break; }
                case "CallObjectMethod": case "CallNativeMethod": { const v = args(y), r = pop(); stack.push(X.method(r, K[a], v, T[T.length - 1 - y], T.slice(T.length - y), code[i + 1]?.o === "Pop")); break; }
                case "GetNativeProperty": stack.push(X.property(pop(), K[a], ty(0))); break;
                case "CallNative": { const v = args(y); stack.push(X.native(M.natives[a], v, T.slice(T.length - y), code[i + 1]?.o === "Pop")); break; }
                case "CreateObject": stack.push(X.object(a)); break;
                case "CreateError": { const m = pop(), c = a === 2 ? pop() : lit("FLET4000"); stack.push(X.error(c, m)); break; }
                case "GetObjectField": stack.push(X.getField(pop(), a, y, f.sets?.[i]?.s.at(-1))); break;
                case "SetObjectField": case "InitializeObjectField": { const v = pop(), r = pop(), e = X.setField(r, a, y, v, f.sets?.[i]?.s.at(-2), f.sets?.[i]?.s.at(-1)); if (code[i + 1]?.o === "Pop" && i + 1 < b.e) { doit(e); i++; } else stack.push(e); break; }
                case "CreateList": stack.push({ k: "arr", a: args(a), c: 3 }); stack[stack.length - 1].c = Math.max(1, top(...stack[stack.length - 1].a)); break;
                case "CreateMap": stack.push(X.map(args(2 * a))); break;
                case "GetIndex": { const j = pop(), c = pop(); stack.push(X.index(c, j, ty(1), ty(0))); break; }
                case "SetIndex": { const v = pop(), j = pop(), c = pop(), e = X.setIndex(c, j, v, ty(2), ty(1), f.sets?.[i]?.s.at(-3), !(code[i + 1]?.o === "Pop" && i + 1 < b.e)); if (code[i + 1]?.o === "Pop" && i + 1 < b.e) { doit(e); i++; } else stack.push(e); break; }
                case "SliceList": stack.push(X.run("$ls", (([l, from, to, step]) => [l, from, to, step])(args(4)))); break;
                case "GetIterationVersion": stack.push(X.iterate("version", args(1), ty(0))); break;
                case "GetIterationCount": stack.push(X.iterate("count", args(2), ty(1))); break;
                case "GetIterationItem": stack.push(X.iterate("item", args(3), ty(2))); break;
                case "GetIterationValue": stack.push(X.iterate("value", args(3), ty(2))); break;
                case "CheckRangeStep": { const v = stack[stack.length - 1]; if (v.k === "lit" && v.v !== 0) break; const w = steady(pop()); stack.push(w); doit(X.run("$rs", [w])); break; }
                case "EnterTry": before(null); break;
                case "LeaveTry": before(null); break;
                case "LeaveCatch": break;
                case "Throw": if (a === 1) { before(null); out.push({ s: "rethrow" }); } else { const e = pop(); before(null); out.push({ s: "throw", e: X.thrown(e, ty(0)) }); } break;
                case "Return": { const e = pop(); stack.length = 0; out.push({ s: "ret", e: X.result(f, e, ty(0)) }); break; }
                case "Halt": break;
                case "Pop": { const e = pop(); if (e.k !== "ref" && e.c === 3) doit(X.dropped(e)); break; }
                case "MakeClosure": stack.push(X.closure(a, f)); break;
                case "CallValue": { const v = args(y), g = pop(); stack.push(X.callValue(g, v, T[T.length - 1 - y], code[i + 1]?.o === "Pop")); break; }
                case "FreshLocalCell": before(local(a)); out.push({ s: "fresh", v: local(a) }); break;
                case "FreshGlobalCell": before(X.global(a)); X.global(a).fresh = X.global(a).boxed = true; out.push({ s: "fresh", v: X.global(a) }); break;
                case "MakeEnum": stack.push(X.variant(a, y, args(M.enums[a][2][y]))); break;
                case "IsEnumVariant": stack.push({ ...X.isVariant(pop(), a, y, ty(0)), bool: true }); break;
                case "GetEnumPayload": stack.push(X.payload(pop(), a, ty(0))); break;
                case "MakeRecord": stack.push(X.record(a, args(y))); break;
                case "CopyRecord": stack.push(X.copyRecord(pop(), a, f.sets?.[i]?.s.at(-1))); break;
                case "GetRecordField": stack.push(X.field(pop(), a, y, f.sets?.[i]?.s.at(-1))); break;
                case "UpdateRecordField": { const v = pop(), r = pop(); stack.push(X.update(r, a, y, v, f.sets?.[i]?.s.at(-2))); break; }
                case "CreateCollection": stack.push(X.collection(a, y === 1 ? pop() : null)); break;
                case "CreateFuture": stack.push(X.future()); break;
                case "CompleteFuture": { const r = pop(), w = pop(); doit(X.complete(w, r)); break; }
                case "CompletedFuture": if (a > 1) { const v = pop(), w = pop(); stack.push(X.waits(w, v, a)); break; } stack.push(X.completed(pop(), a)); break;
                case "FutureThen": { const g = pop(), w = pop(), k = a ? pop() : NIL; doit(X.run("_wa", [w, g, k])); break; }
                case "AppendChildren": { const v = pop(), l = pop(); doit(X.run("$kids", [l, v])); break; }
                default: throw new Error(`tree: ${o}`);
            }
        }
        return out;
    }

    // ---- All blocks, in an order where what comes before is known; what is left on the stack goes on as it is when there is one
    // way in, and waits in a variable where several ways meet.
    const given = new Map([[0, []]]), ways = new Map(); // ways: a block that several lead to -> [from, the stack it brings]
    const reads = (e, v) => { if (e.k === "var") return e.v === v; for (const [o, i] of under(e)) if (reads(o[i], v)) return true; return false; };
    const bring = (from, t, stack, vars) => {
        const moves = [];
        stack.forEach((e, d) => { const v = vars[d]; if (v.k === "ref" || (e.k === "var" && e.v === v)) return; if (stack.some((x, j) => j > d && x.k !== "ref" && reads(x, v))) throw new Error("a stack whose places change among themselves"); moves.push({ s: "do", e: set(v, copy(e)) }); });
        B[from].leave.set(t, moves);
    };
    for (const k of order) {
        const b = B[k];
        if (ways.has(k)) { // every way in but a loop's own is known now
            const all = ways.get(k), depth0 = all[0][1].length;
            const vars = Array.from({ length: depth0 }, (_, d) => { const e = all[0][1][d]; if (e.k === "ref") return e; const one = e.k === "var" && !e.v.shared && all.every(([, s]) => s[d].k === "var" && s[d].v === e.v); return one && (e.v.temp || !b.loop) ? e.v : temp(); });
            b.vars = vars;
            for (const [from, s] of all) bring(from, k, s, vars);
            given.set(k, vars.map((v) => (v.k === "ref" ? v : read(v))));
        }
        const stack = given.get(k) ?? [];
        b.out = run(b, stack);
        b.leave = new Map();
        b.next.forEach((t, j) => {
            const to = B[t];
            if (b.end === "EnterTry" && j === 1) { to.caught = { of: f, temp: true, n: temps.length, caught: true }; temps.push(to.caught); given.set(t, [...stack.map(copy), read(to.caught)]); return; }
            if (to.pred.length === 1) { given.set(t, j === 0 ? stack : stack.map(copy)); return; }
            if (rank.get(t) <= rank.get(k)) { bring(k, t, stack, to.vars); return; }
            (ways.get(t) ?? ways.set(t, []).get(t)).push([k, j === 0 ? stack : stack.map(copy)]);
        });
    }
    function copy(e) { if (e.k === "lit" || e.k === "ref" || e.k === "fn") return e; if (e.k === "var") return { ...e }; const c = { ...e }; if (e.a && Array.isArray(e.a)) c.a = e.a.map(copy); if (e.t && Array.isArray(e.t)) c.t = e.t.map((x) => (Array.isArray(x) ? [copy(x[0]), x[1]] : x)); for (const k of ["e", "l", "r", "q", "b", "f"]) if (e[k] && typeof e[k] === "object") c[k] = copy(e[k]); if (e.k === "cond") c.a = copy(e.a); return c; }

    // ---- The nesting
    let labels = 0;
    const place = (k, inside) => {
        const b = B[k], kids = children.get(k).slice().sort((x, y) => rank.get(y) - rank.get(x)); // the last one is the outermost
        const within = (list, ctx) => {
            if (list.length === 0) return end(k, ctx);
            const [y, ...rest] = list, l = { id: ++labels, to: y };
            return [{ s: "block", l, body: within(rest, [{ kind: "block", l }, ...ctx]) }, ...place(y, ctx)];
        };
        if (b.loop) { const l = { id: ++labels, to: k }; return [{ s: "loop", l, body: within(kids, [{ kind: "loop", l }, ...inside]) }]; }
        return within(kids, inside);
    };
    const go = (from, t, ctx) => {
        const moves = B[from].leave.get(t) ?? [];
        if (rank.get(t) <= rank.get(from)) { const c = ctx.find((x) => x.kind === "loop" && x.l.to === t); return [...moves, { s: "next", l: c.l }]; }
        if (B[t].merge) { const c = ctx.find((x) => x.kind === "block" && x.l.to === t); if (!c) throw new Error("no block ends there"); return [...moves, { s: "leave", l: c.l }]; }
        return [...moves, ...place(t, ctx)];
    };
    const end = (k, ctx) => {
        const b = B[k];
        if (b.end === "EnterTry") return [...b.out, { s: "try", body: go(k, b.next[0], ctx), v: B[b.next[1]].caught, type: b.type, handler: go(k, b.next[1], ctx) }];
        // The top code has no Return: its end is an exit too, or a loop around it would start again.
        if (b.next.length === 0) return f === X.P.top && !["ret", "throw", "rethrow"].includes(b.out[b.out.length - 1]?.s) ? [...b.out, { s: "ret", e: NIL, top: true }] : b.out;
        if (b.next.length === 1) return [...b.out, ...go(k, b.next[0], ctx)];
        return b.next[0] === b.next[1] ? [...b.out, { s: "do", e: b.test }, ...go(k, b.next[0], ctx)] : [...b.out, { s: "if", q: b.test, a: go(k, b.next[0], ctx), b: go(k, b.next[1], ctx) }];
    };
    f.body = place(0, []);
    f.temps = temps;
    return f;
}
