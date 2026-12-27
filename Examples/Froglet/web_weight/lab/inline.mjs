// inline.mjs: a function put where it is called, when that is shorter: it is called once, or it says less than its call.
import { NIL, lit, read, set, under } from "./tree.mjs";
import { count, heads, lists, put, refold } from "./shorten.mjs";

/** The statements and expressions of a function that are its own (not of the closures in it): w(holder, key). */
const each = (list, w) => { const e = (o, k) => { w(o, k); if (o[k].k === "fn") return; for (const [p, i] of under(o[k])) e(p, i); }; for (const x of list) { for (const [o, k] of heads(x)) e(o, k); for (const l of lists(x)) each(l, w); } };
const weigh = (e) => (e.k === "lit" ? Math.min(e.t.length, 12) : e.k === "var" ? 1 : e.k === "set" ? 2 + weigh(e.e) : e.k === "fn" ? 99 : (e.k === "call" ? 3 : e.k === "js" ? e.t.reduce((a, x) => a + (typeof x === "string" ? x.length : 0), 0) : 2) + under(e).reduce((a, [o, i]) => a + weigh(o[i]) + 1, 0));
const copy = (e, as) => { if (e.k === "var") return as.has(e.v) ? { ...e, v: as.get(e.v) } : { ...e }; const c = { ...e }; if (e.k === "set" && as.has(e.v)) c.v = as.get(e.v); if (e.k === "js") c.t = e.t.map((x) => (Array.isArray(x) ? [copy(x[0], as), x[1]] : x)); else if (Array.isArray(e.a)) c.a = e.a.map((x) => copy(x, as)); for (const k of ["e", "l", "r", "q", "b", "a", "f"]) if (e[k] && typeof e[k] === "object" && !Array.isArray(e[k])) c[k] = copy(e[k], as); return c; };

export function inline(P, written, { X, exported, errors }) {
    const { M } = P, keep = new Set([M.app, M.start, ...errors, ...exported.map((n) => P.funcs.findIndex((f) => f.name === n)), ...M.classes.flatMap((c) => Object.values(c[3]))]);
    const every = []; const add = (f) => { every.push(f); each(f.body, (o, k) => { if (o[k].k === "fn") add(o[k].F); }); };
    const census = () => {
        every.length = 0; [P.top, ...written].forEach(add);
        for (const f of written) { f.calls = 0; f.asValue = keep.has(f.index) ? 1 : 0; }
        for (const f of every) each(f.body, (o, k) => { const e = o[k]; if (e.k === "call" && e.to) e.to.calls++; if (e.k === "lit" && e.v && typeof e.v === "object" && e.v.function !== undefined) P.funcs[e.v.function].asValue++; });
    };
    for (let round = 0; round < 6; round++) {
        census();
        let some = 0;
        const own = (F) => F.vars.filter(Boolean).concat(F.temps ?? []).filter(Boolean);
        const simple = (F) => { // one expression, whose parameters are read once each at most
            if (F.body.length !== 1 || !["ret", "do"].includes(F.body[0].s) || F.vars.some((v) => v?.shared)) return null;
            const e = F.body[0].e; let bad = false; each(F.body, (o, k) => { const x = o[k]; if (x.k === "fn" || (x.k === "set" && x.v.of === F) || (x.k === "call" && x.to === F)) bad = true; });
            return bad ? null : e;
        };
        for (const F of written) { F.simple = simple(F); F.simpleEnd = F.body[0]?.s; F.weight = F.simple ? weigh(F.simple) : 0; F.many = F.calls; F.n = F.simple ? count(F) : null; }
        const changed = new Set();
        // What a function was made of may name one that has just gone into it: it is looked at again before anyone copies it.
        const change = (G) => { some++; changed.add(G); if (G.simple) { G.simple = simple(G); G.simpleEnd = G.body[0]?.s; if (G.simple) { G.weight = weigh(G.simple); G.n = count(G); } } };
        for (const G of every) {
            if (G.gone) continue; // its statements are another's by now
            // Expressions: from the inside out. Taking a function in never changes how often G sets a variable: counted once.
            let sets = null;
            const go = (o, k) => {
                if (o[k].k === "fn") return;
                for (const [p, i] of under(o[k])) go(p, i);
                const e = o[k], F = e.k === "call" ? e.to : null;
                if (!F || !F.simple || F === G) return;
                const once = F.calls === 1 && !F.asValue, room = 4 + e.a.reduce((a, x) => a + weigh(x) + 1, 0);
                const more1 = F.weight - F.params - room + e.a.reduce((a, x) => a + weigh(x), 0); // what one more copy costs; all of them save the function itself
                if (!once && more1 > 0 && (F.asValue || more1 * F.many > F.weight + 6)) return;
                if (e.a.length !== F.params) return; // an error the machine tells
                const box = { x: copy(F.simple, new Map()) }, reads = Array.from({ length: F.params }, (_, p) => F.n.get(F.local(p))?.reads ?? 0);
                for (let p = F.params - 1; p >= 0; p--) {
                    const v = F.local(p), a = e.a[p];
                    if (reads[p] === 0) { if (a.c < 3) continue; return; }
                    if (a.k === "lit" || (a.k === "var" && !a.v.shared && !a.v.global && !a.v.fresh && steadyIn(G, a.v, (sets ??= count(G))))) { swap(box, "x", v, a); continue; }
                    if (reads[p] !== 1 || put(box, "x", v, a) !== "done") return;
                }
                o[k] = F.simpleEnd === "do" ? { k: "seq", a: [box.x, NIL], c: 3 } : box.x; F.calls--;
                // What the copy calls is called once more.
                const more = (x) => { if (x.k === "call" && x.to) x.to.calls++; if (x.k === "lit" && x.v && typeof x.v === "object" && x.v.function !== undefined) P.funcs[x.v.function].asValue++; for (const [q, i] of under(x)) more(q[i]); }; more(F.simple); change(G);
            };
            const all = (l) => { for (const x of l) { for (const [o, k] of heads(x)) go(o, k); lists(x).forEach(all); } };
            all(G.body);
            // Statements: a function called once, whose only end is its last one.
            const splice = (l, loop) => {
                for (let i = 0; i < l.length; i++) {
                    const x = l[i];
                    lists(x).forEach((y) => splice(y, loop || x.s === "loop" || x.s === "of"));
                    if (!["do", "ret"].includes(x.s)) continue;
                    let c = x.e, to = null; if (c.k === "set") { to = c; c = c.e; } if (c.k === "seq" && c.a.length === 2 && c.a[1] === NIL && x.s === "do" && !to) c = c.a[0];
                    const F = c.k === "call" ? c.to : null;
                    if (!F || F === G || F.calls !== 1 || F.asValue || !straight(F.body)) continue;
                    if (loop && F.vars.some((v) => v?.shared)) continue;
                    let inG = false; each(F.body, (o, k) => { if (o[k].k === "call" && o[k].to === F) inG = true; }); if (inG) continue;
                    const body = F.body, end = body[body.length - 1], value = end?.s === "ret" && !end.top ? body.pop().e : NIL; if (body[body.length - 1]?.top) body.pop();
                    const args = c.a.map((a, p) => ({ s: "do", e: set(F.local(p), a) }));
                    for (const v of own(F)) { v.of = G; v.param = false; if (!v.temp) { v.temp = true; v.local = false; } v.n = G.temps.push(v) - 1; }
                    const moved = (y) => { if (y.k === "fn") y.F.parent = G; }; each(body, (o, k) => moved(o[k])); each([{ s: "do", e: value }], (o, k) => moved(o[k]));
                    const last = to ? { s: x.s, e: { ...to, e: value } } : { s: x.s, e: value, ...(x.s === "ret" && G.void ? { top: true } : {}) };
                    l.splice(i, 1, ...args, ...body, ...(x.s === "do" && !to && value.c < 3 ? [] : [last]));
                    F.calls = 0; F.gone = true; change(G); i--;
                }
            };
            splice(G.body, G === P.top ? false : false);
        }
        for (const G of changed) refold(G);
        // Functions that nobody calls any more.
        for (let again = true; again; ) { again = false; census(); for (const F of written) if (!F.gone && !F.calls && !F.asValue) { F.gone = true; again = true; } for (let i = written.length - 1; i >= 0; i--) if (written[i].gone) written.splice(i, 1); }
        for (let i = written.length - 1; i >= 0; i--) if (written[i].gone) written.splice(i, 1);
        if (!some) break;
    }
}
/** After the functions have been put in each other: variables that nobody reads, parameters that nobody reads, and what the
 *  variables of the module start as, said where they are declared. */
export function tidyUp(P, written, { globals, firsts, exported }) {
    const every = []; const add = (f) => { every.push(f); each(f.body, (o, k) => { if (o[k].k === "fn") add(o[k].F); }); };
    const survey = () => { every.length = 0; [P.top, ...written].forEach(add); };
    survey();
    // A variable of the module that is only ever set.
    const read = new Set(), fresh = new Set(); for (const f of every) each(f.body, (o, k) => { const e = o[k]; if (e.k === "var") read.add(e.v); }); for (const f of every) (function go(l) { for (const x of l) { if (x.s === "fresh") fresh.add(x.v); lists(x).forEach(go); } })(f.body);
    let gone = false;
    for (const f of every) each(f.body, (o, k) => { const e = o[k]; if (e.k === "set" && e.v.global && !read.has(e.v) && !fresh.has(e.v)) { o[k] = e.e; gone = true; const i = globals.indexOf(e.v); if (i >= 0) globals[i] = undefined; } });
    if (gone) { [P.top, ...written].forEach(refold); survey(); }
    // A parameter that nobody reads, where every caller is known.
    const keep = new Set([P.M.app, P.M.start, ...(P.M.errors ?? []), ...exported.map((n) => P.funcs.findIndex((f) => f.name === n)), ...P.M.classes.flatMap((c) => Object.values(c[3]))]), calls = new Map();
    for (const f of every) each(f.body, (o, k) => { const e = o[k]; if (e.k === "call" && e.to) (calls.get(e.to) ?? calls.set(e.to, []).get(e.to)).push(e); if (e.k === "lit" && e.v && typeof e.v === "object" && e.v.function !== undefined) keep.add(e.v.function); });
    for (const F of written) {
        if (keep.has(F.index) || F.closure) continue;
        const n = count(F), all = calls.get(F) ?? [];
        for (let p = 0; p < F.params; p++) { const c = n.get(F.local(p)); if ((c && (c.reads || c.sets || c.fresh)) || F.local(p).shared || !all.every((e) => e.a[p] && e.a[p].c < 3)) continue; (F.skip ??= new Set()).add(p); }
    }
    // What was given to such a parameter may itself be what kept a variable.
    if (written.some((F) => F.skip)) for (const l of calls.values()) for (const e of l) if (e.to.skip) for (const p of e.to.skip) e.a[p] = NIL;
    // The first statements of the program: a variable of the module given a value that asks for nothing.
    const body = P.top.body, plain = (e) => e.k === "lit" || (e.k === "arr" && e.a.every(plain)) || (e.k === "js" && e.t.length === 1 && e.t[0] === "new Map");
    while (body[0]?.s === "do" && body[0].e.k === "set" && body[0].e.v.global && !firsts.has(body[0].e.v) && !fresh.has(body[0].e.v) && plain(body[0].e.e)) firsts.set(body[0].e.v, body.shift().e.e);
}
/** Whether every function given to a listener is written there, and so is a new one each time. */
tidyUp.fresh = (P, written) => { let ok = true; const go = (f) => each(f.body, (o, k) => { const e = o[k]; if (e.k === "call" && e.f === "_on" && e.a[2].k !== "fn") ok = false; if (e.k === "fn") go(e.F); }); [P.top, ...written].forEach(go); return ok; };
const swap = (o, k, v, e) => { if (o[k].k === "var" && o[k].v === v) { o[k] = e.k === "var" ? { ...e } : e; return; } for (const [p, i] of under(o[k])) swap(p, i, v, e); };
/** A variable that is set once, or a parameter that never is: the same wherever it is read. */
const steadyIn = (G, v, counts) => { if (v.of !== G) return false; const n = counts.get(v); return !n || n.sets === (v.param ? 0 : 1); };
/** Statements whose only end is the last one. */
const straight = (l) => l.every((x, i) => (x.s === "ret" ? i === l.length - 1 : x.s === "rethrow" ? false : lists(x).every((y) => !hasRet(y))));
const hasRet = (l) => l.some((x) => x.s === "ret" || lists(x).some(hasRet));
