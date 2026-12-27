// shorten.mjs: the statements of tree.mjs in their short forms: blocks without labels, `for` with its test and its step,
// conditions as expressions, a value used once put where it is used, and where each variable is declared.
import { NIL, bin, isBool, js, lit, not, read, set, under } from "./tree.mjs";

/** `v = v + 1`, as the machine adds ($a) or as small numbers do. */
const byOne = (e) => (e.e.k === "call" && e.e.f === "$a" && e.e.a[0].k === "var" && e.e.a[0].v === e.v && e.e.a[1].v === 1) || (e.e.k === "bin" && e.e.o === "+" && e.e.l.k === "var" && e.e.l.v === e.v && e.e.r.v === 1);
const EXIT = new Set(["ret", "throw", "rethrow", "leave", "next", "exit"]);
const ends = (list) => { const x = list[list.length - 1]; return !!x && (EXIT.has(x.s) || (x.s === "if" && ends(x.a) && ends(x.b)) || (x.s === "try" && ends(x.body) && ends(x.handler)) || (x.s === "loop" && !uses(x.body, "exit", x.l) && !x.q)); };
const lists = (x) => (x.s === "if" ? [x.a, x.b] : x.s === "block" || x.s === "loop" || x.s === "of" ? [x.body] : x.s === "try" ? [x.body, x.handler] : []);
const uses = (list, kind, l) => list.some((x) => (x.s === kind && x.l === l) || lists(x).some((y) => uses(y, kind, l)));
const heads = (x) => (x.s === "do" || x.s === "ret" || x.s === "throw" ? [[x, "e"]] : x.s === "if" || x.s === "of" ? [[x, "q"]] : x.s === "loop" ? [...(x.q ? [[x, "q"]] : []), ...(x.u ?? []).map((_, i) => [x.u, i])] : []);

/** The same statements, with each jump to the end of block `l` as another jump. */
const turn = (list, l, to) => list.map((y) => (y.s === "leave" && y.l === l ? { ...to } : y.s === "if" ? { ...y, a: turn(y.a, l, to), b: turn(y.b, l, to) } : y.s === "block" || y.s === "loop" || y.s === "of" ? { ...y, body: turn(y.body, l, to) } : y.s === "try" ? { ...y, body: turn(y.body, l, to), handler: turn(y.handler, l, to) } : y));

/** Without needless jumps. `tail`: the labels that the end of this list reaches by itself; `loop`: the loop whose next turn it does. */
function nest(list, tail, loop) {
    const out = [];
    for (let i = 0; i < list.length; i++) {
        const x = list[i], last = i === list.length - 1, t = last ? tail : new Set(), n = last ? loop : null;
        if (x.s === "leave" && last && tail.has(x.l)) break;
        if (x.s === "next" && last && loop === x.l) break;
        if (EXIT.has(x.s)) { out.push(x); break; }
        if (x.s === "block") {
            const body = nest(x.body, new Set([...t, x.l]), n), end = body[body.length - 1];
            if (!uses(body, "leave", x.l)) out.push(...body);
            // A loop whose exits are this block's end: they leave the loop.
            else if (end.s === "loop" && !uses(body.slice(0, -1), "leave", x.l)) out.push(...body.slice(0, -1), { ...end, body: turn(end.body, x.l, { s: "exit", l: end.l }) });
            else out.push({ ...x, body });
        } else if (x.s === "loop") {
            // What a loop does once is found inside it, because only the loop leads there: it comes after the loop.
            let raw = x.body, after = null;
            const at = raw.findIndex((y) => y.s === "block"), rest = raw.slice(at + 1);
            if (at >= 0 && rest.length && ends(raw[at].body) && ends(rest) && !uses(rest, "next", x.l) && !uses(raw, "exit", x.l)) { after = rest; raw = [...raw.slice(0, at), ...turn(raw[at].body, raw[at].l, { s: "exit", l: x.l })]; }
            let body = nest(raw, new Set(), x.l);
            if (!after && !x.q && !uses(body, "exit", x.l)) {
                const k = body.findIndex((y) => y.s !== "do"), y = body[k];
                if (y?.s === "if" && !y.b.length && ends(y.a) && !uses(y.a, "next", x.l)) { after = y.a; body = [...body.slice(0, k), { ...y, a: [{ s: "exit", l: x.l }] }, ...body.slice(k + 1)]; }
            }
            out.push({ ...x, body });
            if (after) { out.push(...nest(after, tail, loop)); break; } // nothing else led past the loop
        } else if (x.s === "if") {
            const a = nest(x.a, t, n), b = nest(x.b, t, n);
            if (!last && (ends(a) || ends(b))) { // what follows belongs to the arm that goes on
                if (ends(a) && ends(b)) { out.push({ ...x, a, b }); break; }
                const rest = list.slice(i + 1);
                if (ends(a)) { out.push({ ...x, a, b: [] }, ...nest([...x.b, ...rest], tail, loop)); break; }
                out.push({ s: "if", q: not(x.q), a: b, b: [] }, ...nest([...x.a, ...rest], tail, loop)); break;
            }
            if (last && ends(a) && b.length) { out.push({ ...x, a, b: [] }, ...b); break; }
            if (last && ends(b) && a.length) { out.push({ s: "if", q: not(x.q), a: b, b: [] }, ...a); break; }
            out.push({ ...x, a, b });
        } else if (x.s === "of") out.push({ ...x, body: nest(x.body, new Set(), x.l) });
        else if (x.s === "try") out.push({ ...x, body: nest(x.body, t, n), handler: nest(x.handler, t, n) });
        else out.push(x);
    }
    return out;
}

/** The end of the top code needs no exit. */
const last = (list) => { const x = list[list.length - 1]; if (x?.top) list.pop(); else if (x?.s === "if") { last(x.a); last(x.b); } else if (x?.s === "try") { last(x.body); last(x.handler); } return list; };

/** Counts, over a function and the closures in it: variable -> {reads, sets}. */
export function count(f) {
    const n = new Map(), of = (v) => n.get(v) ?? (n.set(v, { reads: 0, sets: 0 }), n.get(v));
    const expr = (e) => { if (e.k === "var") of(e.v).reads++; else if (e.k === "set") of(e.v).sets++; else if (e.k === "fn") { all(e.F.body); return; } for (const [o, i] of under(e)) expr(o[i]); };
    const all = (list) => { for (const x of list) { for (const [o, i] of heads(x)) expr(o[i]); if (x.s === "fresh") of(x.v).fresh = true; if ((x.s === "try" || x.s === "of") && x.v) of(x.v).sets++; for (const l of lists(x)) all(l); } };
    all(f.body);
    return n;
}
const readsVar = (e, v) => { if (e.k === "var") return e.v === v; if (e.k === "fn") return v.shared === true; for (const [o, i] of under(e)) if (readsVar(o[i], v)) return true; return false; };
const setsAny = (e, vs) => { if (e.k === "set" && vs.has(e.v)) return true; for (const [o, i] of under(e)) if (setsAny(o[i], vs)) return true; return false; };
const varsOf = (e, into = new Set()) => { if (e.k === "var") into.add(e.v); for (const [o, i] of under(e)) varsOf(o[i], into); return into; };
/** Whether `e` may be computed after all of `x` instead of before. */
const commute = (e, x) => {
    if (e.c === 0) return true;
    if (x.k === "var") return !setsAny(e, new Set([x.v])) && !(x.v.shared && e.c === 3);
    if (x.k === "lit" || x.k === "fn") return true;
    if (x.k === "set" && (readsVar(e, x.v) || (x.v.shared && e.c >= 2))) return false;
    if ((x.k === "call" || x.k === "js") && ((e.c === 3 && x.c >= 2) || (e.c === 2 && x.c === 3))) return false;
    for (const [o, i] of under(x)) if (!commute(e, o[i])) return false;
    return true;
};

/** Puts `e` where `v` is read in an expression, when everything computed before that place may come first. */
export function put(holder, key, v, e) {
    const x = holder[key];
    if (x.k === "var" && x.v === v) { holder[key] = e; return "done"; }
    if (x.k === "fn" || x.k === "var" || x.k === "lit") return readsVar(x, v) ? "no" : commute(e, x) ? "pass" : "no";
    for (const [o, i, maybe] of under(x)) {
        if (maybe && e.c === 3) { if (readsVar(o[i], v) || !commute(e, o[i])) return "no"; continue; }
        const r = put(o, i, v, e);
        if (r === "done") { raise(x); return r; }
        if (r === "no") return r;
    }
    if (x.k === "set") return readsVar(e, x.v) || (x.v.shared && e.c >= 2) ? "no" : "pass";
    if (x.k === "call" || x.k === "js") return (e.c === 3 && x.c >= 2) || (e.c === 2 && x.c === 3) ? "no" : "pass";
    return "pass";
}
const raise = (x) => { let c = x.c; for (const [o, i] of under(x)) c = Math.max(c, o[i].c); x.c = c; };

const same = (a, b) => a === b || (a.k === b.k && (a.k === "var" ? a.v === b.v : a.k === "lit" ? a.t === b.t : false));
const isNull = (e) => e.k === "lit" && e.v === null;
/** One expression in its short form, its parts first. */
function short(e) {
    if (e.k === "fn") return e;
    for (const [o, i] of under(e)) o[i] = short(o[i]);
    // (x ?? null) ?? y   ->   x ?? y;   (x ?? null) == null   ->   x == null
    if (e.k === "bin" && (e.o === "??" || ((e.o === "==" || e.o === "!=") && isNull(e.r))) && e.l.k === "bin" && e.l.o === "??" && isNull(e.l.r)) return short({ ...e, l: e.l.l });
    if (e.k === "bin" && ["<", "<=", ">", ">="].includes(e.o) && e.l.k === "lit" && e.r.k === "lit" && typeof e.l.v === "number" && typeof e.r.v === "number") return lit({ "<": e.l.v < e.r.v, "<=": e.l.v <= e.r.v, ">": e.l.v > e.r.v, ">=": e.l.v >= e.r.v }[e.o]);
    if (e.k === "cond") {
        if (e.q.k === "un" && e.q.o === "!") return short({ ...e, q: e.q.e, a: e.b, b: e.a });
        if (e.q.k === "lit") return e.q.v ? e.a : e.b;
        const { q, a, b } = e;
        if (isBool(q)) {
            if (a.v === true && b.v === false && a.k === "lit" && b.k === "lit") return q;
            if (a.v === false && b.v === true && a.k === "lit" && b.k === "lit") return not(q);
            if (a.k === "lit" && a.v === true && isBool(b)) return bin("||", q, b);
            if (b.k === "lit" && b.v === false && isBool(a)) return bin("&&", q, a);
            if (a.k === "lit" && a.v === false && isBool(b)) return bin("&&", not(q), b);
            if (b.k === "lit" && b.v === true && isBool(a)) return bin("||", not(q), a);
        }
        // x == null ? y : x   ->   x ?? y
        if (q.k === "bin" && (q.o === "==" || q.o === "!=") && isNull(q.r)) {
            const [none, some] = q.o === "==" ? [a, b] : [b, a];
            if (q.l.k === "var" && same(q.l, some)) return bin("??", some, none);
            if (q.l.k === "set" && some.k === "var" && some.v === q.l.v) return bin("??", q.l, none);
        }
        if (q.o === "!=" || q.o === "!==") return { ...e, q: not(q), a: b, b: a };
        if (same(a, b)) return q.c < 3 ? a : { k: "seq", a: [q, a], c: 3 };
    }
    // What a part does before it gives its value is done before the whole, when nothing of the whole comes first.
    if (e.k !== "seq" && e.k !== "lit" && e.k !== "var") { const first = under(e).next().value; if (first && first[0][first[1]].k === "seq") { const s = first[0][first[1]]; first[0][first[1]] = s.a[s.a.length - 1]; return { k: "seq", a: [...s.a.slice(0, -1), short(e)], c: 3 }; } }
    if (e.k === "seq" && e.a.some((x, i) => x.c < 3 && i < e.a.length - 1)) { const a = e.a.filter((x, i) => x.c === 3 || i === e.a.length - 1); if (a.length === 1) return a[0]; e = { ...e, a }; }
    if (e.k === "seq" && e.a.some((x) => x.k === "seq")) e = { ...e, a: e.a.flatMap((x) => (x.k === "seq" ? x.a : [x])) };
    // (v = x, v)   ->   v = x
    if (e.k === "seq") for (let i = e.a.length - 1; i > 0; i--) if (e.a[i].k === "var" && e.a[i - 1].k === "set" && e.a[i - 1].v === e.a[i].v && i === e.a.length - 1) { const a = e.a.slice(0, i); return a.length === 1 ? a[0] : { ...e, a }; }
    if (e.k === "un" && e.o === "!" && isBool(e.e)) { const n = not(e.e); if (n.k !== "un") return n; if (e.e.k === "un" && e.e.o === "!" && isBool(e.e.e)) return e.e.e; }
    // (() => x)()   ->   x
    if (e.k === "call" && typeof e.f !== "string" && e.f.k === "fn" && !e.a.length && !e.f.F.params && e.f.F.body.length === 1 && e.f.F.body[0].s === "ret" && !e.f.F.temps?.length) return e.f.F.body[0].e;
    // a + (b + c)   ->   a + b + c, of texts
    if (e.k === "bin" && e.o === "+" && e.text && e.r.k === "bin" && e.r.o === "+" && e.r.text) return short({ ...e, l: short({ ...e.r, l: e.l, r: e.r.l, text: true }), r: e.r.r });
    // Texts next to each other.
    if (e.k === "bin" && e.o === "+" && e.text && e.r.k === "lit" && typeof e.r.v === "string") {
        if (e.l.k === "lit" && typeof e.l.v === "string") return lit(e.l.v + e.r.v);
        if (e.l.k === "bin" && e.l.text && e.l.r.k === "lit" && typeof e.l.r.v === "string") return { ...e, l: e.l.l, r: lit(e.l.r.v + e.r.v) };
    }
    return e;
}

/** One list: arms as conditions, values where they are used. n: counts. Says whether something changed. */
function fold(list, n, f) {
    let changed = false;
    for (let i = 0, rounds = 0; i < list.length; i++) {
        const x = list[i];
        if (++rounds > 99999) throw new Error("a list that never settles: " + x.s);
        for (const l of lists(x)) if (fold(l, n, f)) changed = true;
        for (const [o, k] of heads(x)) { const e = short(o[k]); if (e !== o[k]) { o[k] = e; changed = true; } }
        if (x.s === "do" && x.e.k === "seq") { const a = x.e.a.filter((e) => e.c === 3); list.splice(i--, 1, ...a.map((e) => ({ s: "do", e }))); changed = true; continue; }
        // l = [a]; l.push(b)   ->   l = [a, b]
        if (x.s === "do" && x.e.k === "set" && x.e.e.k === "arr" && list[i + 1]?.s === "do") {
            const p = list[i + 1].e; if (p.k === "js" && p.t.length === 4 && p.t[1] === ".push(" && p.t[0][0]?.k && p.t[0][0].k === "var" && p.t[0][0].v === x.e.v && !readsVar(p.t[2][0], x.e.v) && !p.t[2][0].spread) { x.e.e.a.push(p.t[2][0]); x.e.e.c = Math.max(1, ...x.e.e.a.map((y) => y.c)); n.get(x.e.v).reads--; list.splice(i + 1, 1); i--; changed = true; continue; }
        }
        // A constant that closures read, set once and before any of them is made.
        if (x.s === "do" && x.e.k === "set" && x.e.v.shared && list === f.body && x.e.v.of === f && !x.e.v.param && !x.e.v.fresh && !x.e.v.is && n.get(x.e.v)?.sets === 1 && list.slice(0, i).every((y) => !mentions(y, x.e.v))) {
            const c = n.get(x.e.v), e = x.e.e, once = e.k === "fn" && c.reads === 1 && e.F.params === 0 && e.F.body.length === 1 && e.F.body[0].s === "ret" && !e.F.temps?.length && called1(f.body, x.e.v);
            if ((e.k === "lit" && (e.t.length < 8 || c.reads === 1)) || once) { x.e.v.is = e; list.splice(i--, 1); c.sets--; changed = true; continue; }
        }
        // b = a, where neither is set again: a stands for both, in the closures too
        if (x.s === "do" && x.e.k === "set" && x.e.e.k === "var" && list === f.body && x.e.v.of === f && !x.e.v.param && !x.e.v.fresh && !x.e.e.v.fresh && x.e.e.v.of === f && !x.e.e.v.global && x.e.v.shared && !x.e.v.is && n.get(x.e.v)?.sets === 1 && (n.get(x.e.e.v)?.sets ?? 0) === (x.e.e.v.param ? 0 : 1)) {
            const a = x.e.e.v, b = x.e.v; a.shared = true; b.is = x.e.e; n.get(a).reads += n.get(b).reads - 1; list.splice(i--, 1); changed = true; continue;
        }
        if (x.s === "do" && x.e.k === "set") {
            const v = x.e.v, c = n.get(v);
            const mine = v.of === f && !v.param && !v.shared;
            if (mine && c && c.reads === 0) { if (x.e.e.c < 3) { list.splice(i--, 1); } else x.e = x.e.e; c.sets--; changed = true; continue; }
            if (x.e.e.k === "var" && x.e.e.v === v) { list.splice(i--, 1); c.sets--; c.reads--; changed = true; continue; }
            if (mine && c.sets === 1 && c.reads === 1 && !v.fresh) {
                let done = false;
                for (let j = i + 1; j < list.length; j++) {
                    const y = list[j], [h] = heads(y);
                    if (!h || y.s === "loop") break;
                    const r = put(h[0], h[1], v, x.e.e);
                    if (r === "done") { done = true; break; }
                    if (r === "no" || y.s !== "do") break;
                }
                if (done) { list.splice(i--, 1); c.sets--; c.reads--; changed = true; continue; }
            }
            // A constant, or another variable that never changes, instead of this one.
            if (mine && c.sets === 1 && !v.fresh && ((x.e.e.k === "lit" && (x.e.e.t.length < 8 || c.reads === 1)) || (x.e.e.k === "var" && !x.e.e.v.shared && x.e.e.v.of === f && (n.get(x.e.e.v)?.sets ?? 0) + (x.e.e.v.param ? 1 : 0) === 1))) { v.is = x.e.e; if (x.e.e.k === "var") n.get(x.e.e.v).reads += c.reads - 1; list.splice(i--, 1); c.sets--; changed = true; continue; }
        }
        if ((x.s === "do" || x.s === "ret" || x.s === "throw" || x.s === "if") && !x.top) {
            const h = x.s === "if" ? "q" : "e", at = x.s === "do" && x.e.k === "set" ? x.e : x, k = at === x ? h : "e";
            if (at[k].k === "seq") { const s = at[k].a; at[k] = s[s.length - 1]; list.splice(i, 1, ...s.slice(0, -1).filter((e) => e.c === 3).map((e) => ({ s: "do", e })), x); i--; changed = true; continue; }
        }
        if (x.s === "do" && x.e.c < 3) { list.splice(i--, 1); changed = true; continue; }
        if (x.s === "do" && x.e.k === "set" && list[i + 1]?.s === "ret" && list[i + 1].e.k === "var" && list[i + 1].e.v === x.e.v) { list[i + 1].e = x.e; list.splice(i--, 1); changed = true; continue; }
        if (x.s === "if") {
            const { a, b, q } = x;
            if (q.k === "lit") { list.splice(i, 1, ...(q.v ? a : b)); i--; changed = true; continue; }
            if (!a.length && !b.length) { list.splice(i--, 1, { s: "do", e: q }); changed = true; continue; }
            if (!a.length) { x.q = not(q); x.a = b; x.b = a; changed = true; i--; continue; }
            if (a.length === 1 && b.length === 1 && a[0].s === "do" && b[0].s === "do" && a[0].e.k === "set" && b[0].e.k === "set" && a[0].e.v === b[0].e.v) {
                const v = a[0].e.v; n.get(v).sets--; list.splice(i--, 1, { s: "do", e: set(v, { k: "cond", q, a: a[0].e.e, b: b[0].e.e, c: Math.max(q.c, a[0].e.e.c, b[0].e.e.c) }) }); changed = true; continue;
            }
            // v = a; if (q) v = b;   ->   v = q ? b : a
            const p = list[i - 1];
            if (!b.length && a.length === 1 && a[0].s === "do" && a[0].e.k === "set" && p?.s === "do" && p.e.k === "set" && p.e.v === a[0].e.v && p.e.e.c <= 1 && !readsVar(q, p.e.v) && !readsVar(a[0].e.e, p.e.v) && !setsAny(q, varsOf(p.e.e)) && !p.e.v.shared) {
                const v = p.e.v; n.get(v).sets--; list.splice(i - 1, 2, { s: "do", e: set(v, { k: "cond", q, a: a[0].e.e, b: p.e.e, c: Math.max(q.c, a[0].e.e.c) }) }); i -= 2; changed = true; continue;
            }
            const next = b.length ? b : list.slice(i + 1, i + 2);
            if (a.length === 1 && a[0].s === "ret" && next.length === 1 && next[0].s === "ret") { list.splice(i, b.length ? 1 : 2, { s: "ret", e: { k: "cond", q, a: a[0].e, b: next[0].e, c: Math.max(q.c, a[0].e.c, next[0].e.c) } }); i--; changed = true; continue; }
            // if (q) { if (r) A }   ->   if (q && r) A
            if (!b.length && a.length === 1 && a[0].s === "if" && !a[0].b.length) { x.q = bin("&&", q, a[0].q); x.a = a[0].a; changed = true; i--; continue; }
        }
        if (x.s === "loop" && !x.q && x.body[0]?.s === "if" && !x.body[0].b.length && x.body[0].a.length === 1 && x.body[0].a[0].s === "exit" && x.body[0].a[0].l === x.l) { x.q = short(not(x.body[0].q)); x.body.shift(); changed = true; }
        if (x.s === "block") {
            // What a block's end skips, as an arm.
            const at = x.body.findIndex((y) => y.s === "if" && !y.b.length && y.a.length && y.a[y.a.length - 1].s === "leave" && y.a[y.a.length - 1].l === x.l);
            if (at >= 0 && at < x.body.length - 1) { const y = x.body[at]; y.b = x.body.splice(at + 1); y.a.pop(); changed = true; const body = nest(x.body, new Set([x.l]), null); if (!uses(body, "leave", x.l)) { list.splice(i--, 1, ...body); continue; } x.body = body; }
            else { const body = nest(x.body, new Set([x.l]), null); if (!uses(body, "leave", x.l)) { list.splice(i--, 1, ...body); changed = true; continue; } }
        }
    }
    return changed;
}
/** Whether a statement has a variable, itself or in a closure. */
const mentions = (x, v) => { let r = false; const e = (y) => { if ((y.k === "var" || y.k === "set") && y.v === v) r = true; if (y.k === "fn") { y.F.body.forEach(s); return; } for (const [o, i] of under(y)) e(o[i]); }, s = (y) => { if (y.s === "fresh" && y.v === v) r = true; for (const [o, k] of heads(y)) e(o[k]); if (y.s === "let") e(y.e); lists(y).forEach((l) => l.forEach(s)); }; s(x); return r; };
/** Whether the one place that reads a variable calls it. */
const called1 = (list, v) => { let r = false; const e = (y) => { if (y.k === "call" && typeof y.f !== "string" && y.f.k === "var" && y.f.v === v) r = true; if (y.k === "fn") { y.F.body.forEach(s); return; } for (const [o, i] of under(y)) e(o[i]); }, s = (y) => { for (const [o, k] of heads(y)) e(o[k]); lists(y).forEach((l) => l.forEach(s)); }; list.forEach(s); return r; };
/** Variables that stand for another expression, replaced where they are read. */
function replace(f) {
    const expr = (o, k) => { for (let n = 0; o[k].k === "var" && o[k].v.is; n++) { if (n > 99) throw new Error("variables that stand for each other"); o[k] = o[k].v.is; } const e = o[k]; if (e.k === "fn") { all(e.F.body); return; } for (const [p, i] of under(e)) expr(p, i); };
    const all = (list) => { for (const x of list) { for (const [o, k] of heads(x)) expr(o, k); for (const l of lists(x)) all(l); } };
    all(f.body);
}
/** The steps of a loop: what every turn ends with. */
function steps(list, f) {
    for (const x of list) {
        for (const l of lists(x)) steps(l, f);
        if (x.s !== "loop" || x.u || !x.q) continue;
        const last = x.body[x.body.length - 1];
        if (last?.s === "do" && last.e.k === "set" && readsVar(x.q, last.e.v) && !uses(x.body, "next", x.l)) { x.u = [last.e]; x.body.pop(); }
        // The rest of a turn in a block, then the step: `leave` that block is `continue`.
        const b = x.body[x.body.length - 1];
        if (x.u && b?.s === "block") x.body = [...x.body.slice(0, -1), ...nest(turn(b.body, b.l, { s: "next", l: x.l }), new Set(), x.l)];
    }
}

/** The short forms again, after something was put in f. */
export function refold(f) { for (let turn = 0; turn < 40; turn++) { const changed = fold(f.body, count(f), f); replace(f); f.body = last(nest(f.body, new Set(), null)); if (!changed) break; } }
/** `for (x of list)`: what the loop does itself (the version, the count, the item, the turn) goes into one helper. */
function lists_(list, f, X) {
    for (const x of list) for (const l of lists(x)) lists_(l, f, X);
    const n = () => count(f), called = (e, names) => e?.k === "call" && names.includes(e.f);
    for (let i = 0; i < list.length; i++) {
        const x = list[i]; if (x.s !== "loop" || !x.q || x.u?.length !== 1 || x.q.k !== "bin" || x.q.o !== "<" || x.q.l.k !== "var" || !called(x.q.r, ["$ic", "_ic", "_lc", "_zl", "_zm"])) continue;
        const at = x.q.l.v, [c, ver] = x.q.r.a, step = x.u[0], body = x.body;
        if (c.k !== "var" || ver.k !== "var" || step.k !== "set" || step.v !== at || !byOne(step)) continue;
        // The item is the first thing the turn reads.
        let first = null; const seek = (o, k) => { if (first !== null) return; const e = o[k]; if (called(e, ["$ii", "_ii", "_li", "_zi", "_zk"])) { first = e.a[0].v === c.v && e.a[1].v === at && e.a[2].v === ver.v ? [o, k] : false; return; } if (e.k !== "var" && e.k !== "lit" && e.k !== "fn") { for (const [p, j] of under(e)) seek(p, j); if (first === null && e.c >= 2) first = false; } };
        for (const y of body) { if (y.s === "fresh" && y === body[0]) continue; const h = heads(y); if (h[0]) seek(h[0][0], h[0][1]); if (first !== null || y.s !== "do") break; }
        if (!first) continue;
        // Set just before: at = 0 and ver = the version of c.
        const back = []; let k = i - 1; for (; k >= 0 && list[k].s === "do" && list[k].e.k === "set"; k--) back.push(k);
        const iv = back.find((j) => list[j].e.v === ver.v && called(list[j].e.e, ["$iv", "_iv", "_lv", "_zv"]) && list[j].e.e.a[0].v === c.v), i0 = back.find((j) => list[j].e.v === at && list[j].e.e.k === "lit" && list[j].e.e.v === 0);
        if (iv === undefined || i0 === undefined || at.shared || ver.v.shared) continue;
        const all = n(), a1 = all.get(at), a2 = all.get(ver.v); if (a1.reads !== 3 || a1.sets !== 2 || a2.reads !== 2 || a2.sets !== 1) continue;
        // `x = item` alone is the loop's own variable; otherwise a new one.
        const y1 = body[0].s === "fresh" ? body[1] : body[0], own = y1.s === "do" && y1.e.k === "set" && first[0] === y1.e && first[1] === "e" && (!y1.e.v.shared || y1.e.v.fresh) && (body[0] === y1 || body[0].v === y1.e.v) && !y1.e.v.param && y1.e.v.of === f && !y1.e.v.global && all.get(y1.e.v).sets === 1 ? y1.e.v : null;
        const v = own ?? { of: f, temp: true, n: f.temps.push(null) - 1 }; if (!own) f.temps[v.n] = v;
        v.turn = true;
        if (own) { body.splice(0, body[0] === y1 ? 1 : 2); v.fresh = false; } else first[0][first[1]] = read(v);
        list[i] = { s: "of", l: x.l, body, v, q: x.q.r.f === "_zl" ? c : x.q.r.f === "_zm" ? js(18, 2, [c, 18], ".keys()") : X.run({ $ic: "_it", _ic: "_ia", _lc: "_il" }[x.q.r.f], [c]) };
        for (const j of [iv, i0].sort((p, q) => q - p)) { list.splice(j, 1); i--; }
    }
}
/** f.body in its short form. `closed`: the closures in it are done first by the caller. */
export function shorten(f, X) {
    f.body = last(nest(f.body, new Set(), null));
    for (let turn = 0; turn < 40; turn++) {
        const n = count(f);
        const changed = fold(f.body, n, f);
        replace(f);
        f.body = last(nest(f.body, new Set(), null));
        if (!changed) break;
    }
    steps(f.body, f);
    if (X.loops) lists_(f.body, f, X);
    for (let turn = 0; turn < 10 && fold(f.body, count(f), f); turn++) replace(f);
    return f;
}

/** A counter that starts at a small number and goes up by one: `i++`, which no list, no range can bring past 2^53. */
export function counters(f) {
    const n = count(f), start = new Map(), go = (l) => { for (const x of l) { if (x.s === "do" && x.e.k === "set" && x.e.e.k === "lit" && Number.isInteger(x.e.e.v) && Math.abs(x.e.e.v) < 2 ** 31) start.set(x.e.v, true); for (const y of lists(x)) go(y); } }; go(f.body);
    const step = (e) => (e.k === "set" && e.e.k === "call" && e.e.f === "$a" && e.e.a[0].v === e.v && e.e.a[0].k === "var" && e.e.a[1].v === 1 && !e.v.shared && !e.v.global && start.has(e.v) && n.get(e.v).sets === 2 ? { k: "js", p: 16, c: 3, t: [[read(e.v), 18], "++"] } : e);
    const up = (l) => { for (const x of l) { if (x.s === "loop" && x.u && x.q && x.q.k === "bin" && x.q.o === "<") x.u = x.u.map(step); for (const y of lists(x)) up(y); } }; up(f.body);
}

/** Where each variable is declared: {s: "let", v, e} in place of its first assignment, or f.declare at the top. */
export function declare(f) {
    const at = new Map(); // variable -> the lists that hold it, outermost first, as a path common to all its places
    const path = [];
    const note = (v) => { if (v.of !== f || v.param) return; const known = at.get(v); if (!known) { at.set(v, path.map((p) => ({ ...p }))); return; } let k = 0; while (k < known.length && k < path.length && known[k].list === path[k].list) { k++; if (known[k - 1].i !== path[k - 1].i) break; } known.length = k; };
    const expr = (e) => { if (e.k === "var" || e.k === "set") note(e.v); if (e.k === "fn") { free(e.F).forEach(note); return; } for (const [o, i] of under(e)) expr(o[i]); };
    const all = (list, loop) => { path.push({ list, i: 0, loop }); list.forEach((x, i) => { path[path.length - 1].i = i; for (const [o, k] of heads(x)) expr(o[k]); if (x.s === "fresh") note(x.v); for (const l of lists(x)) all(l, x.s === "loop" || x.s === "of" ? x : loop); }); path.pop(); };
    all(f.body, null);
    f.declare = [];
    const done = [];
    for (const [v, places] of at) {
        if (v.caught || v.turn) continue; // the catch or the `for (... of ...)` declares it
        const p = places[places.length - 1];
        if (!p) { v.boxed = v.fresh; f.declare.push(v); continue; }
        // The first statement of that list that has the variable.
        const has = (x) => { let r = false; const e = (y) => { if ((y.k === "var" || y.k === "set") && y.v === v) r = true; if (y.k === "fn" && free(y.F).has(v)) r = true; for (const [o, i] of under(y)) e(o[i]); }; const s = (y) => { if (y.s === "fresh" && y.v === v) r = true; for (const [o, k] of heads(y)) e(o[k]); lists(y).forEach((l) => l.forEach(s)); }; s(x); return r; };
        const i = p.list.findIndex(has), x = p.list[i];
        const plain = x.s === "do" && x.e.k === "set" && x.e.v === v && !readsVar(x.e.e, v);
        const next = p.list[i + 1];
        if (plain && (!v.shared || (!p.loop && !v.fresh) || (v.fresh && next?.s === "fresh" && next.v === v))) { done.push([p.list, x, v]); if (next?.s === "fresh" && next.v === v) p.list.splice(i + 1, 1); }
        else if (v.fresh && x.s === "fresh" && x.v === v && next?.s === "do" && next.e.k === "set" && next.e.v === v) { p.list.splice(i, 1); done.push([p.list, next, v]); }
        else { v.boxed = v.fresh; f.declare.push(v); }
    }
    for (const [list, x, v] of done) list[list.indexOf(x)] = { s: "let", v, e: x.e.e };
}
/** The variables a function reads or sets that are not its own. */
export function free(F) {
    if (F.free) return F.free;
    const out = new Set();
    const expr = (e) => { if ((e.k === "var" || e.k === "set") && e.v.of !== F) out.add(e.v); if (e.k === "fn") { for (const v of free(e.F)) if (v.of !== F) out.add(v); return; } for (const [o, i] of under(e)) expr(o[i]); };
    const all = (list) => { for (const x of list) { for (const [o, k] of heads(x)) expr(o[k]); if (x.s === "let") { expr(x.e); if (x.v.of !== F) out.add(x.v); } if (x.s === "fresh" && x.v.of !== F) out.add(x.v); if (x.s === "for") { [...(x.init ?? [])].forEach((y) => all([y])); } for (const l of lists(x)) all(l); } };
    all(F.body);
    return (F.free = out);
}
export { heads, lists, uses, ends, NIL };
