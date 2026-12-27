// effects.mjs: what each function may change, itself and through what it calls, and the checks that this makes needless.
//
//   import { effects } from "./effects.mjs"; effects(P)        after flow(P)
//
// It writes on the instructions:
//   x.safe    a loop (GetIterationVersion, and the count, item and value it leads to) whose collection nothing can change while it
//             runs: FLET2504 cannot happen there
//   x.sure    a read of a Map's key that is there (it was asked for, or set, and nothing removed it since), of a List's place that
//             is there, a removeAt of a place that indexOf gave
// and P.versioned(set): whether a change of one of these collections must be counted, because some loop may ask.
//
// A collection is known by the place of the program that makes it, as in flow.mjs. What is given to code that cannot be followed is
// taken as changed by any call of such code.
import { JUMPS } from "./ir.mjs";

const all = (P) => [P.top, ...P.funcs];
const LIST = new Set(["add", "insert", "addAll", "removeAt", "remove", "clear", "pop", "truncate", "resize", "sort", "reverse"]), MAP = new Set(["set", "remove", "clear"]);
const SHRINK = new Set(["removeAt", "remove", "clear", "pop", "truncate", "resize"]), CALLS = new Set(["any", "all", "count", "find", "filter", "where", "map", "forEach", "sort", "sorted"]);
// The page's calls that run no code of the program before they come back; and those that may move the focus or take what has it out of the page:
// the browser then tells the listeners of these events at once.
const QUIET = /^std\.(str|print|len|Int|Float|min|max|clamp|now|typeOf|toUtf8|fromUtf8|range|assert|panic|json\..*)$|^nativemath\.|^std\.dom\.(document|window|setTimeout|setInterval|clearTimeout|clearInterval|send|\$Document\.(getElementById|querySelector|querySelectorAll|createElement|createTextNode|createDocumentFragment|body|documentElement|title|title=|activeElement)|\$Element\.(textContent|id|id=|className|className=|tagName|getAttribute|setAttribute|removeAttribute|hasAttribute|toggleAttribute|classList|style|querySelector|querySelectorAll|closest|matches|parentElement|children|firstElementChild|lastElementChild|nextElementSibling|previousElementSibling|childElementCount|cloneNode|content|value|value=|checked|checked=|disabled|hidden|clientWidth|clientHeight|offset\w+|getBoundingClientRect|addEventListener|removeEventListener)|\$DOMRect\..*|\$DOMTokenList\..*|\$Text\.(data|data=|textContent|textContent=|parentElement)|\$DocumentFragment\.(textContent|querySelector|querySelectorAll|children|firstElementChild|lastElementChild|childElementCount|cloneNode)|\$CSSStyleDeclaration\..*|\$Event\..*|\$Window\.\w+|\$Location\.\w+|\$(Document|Window)\.(add|remove)EventListener)$/;
const MOVES = /^std\.dom\.(\$Element\.(textContent=|append|appendChild|prepend|remove|replaceChildren|insertBefore|replaceWith|before|after|focus|blur|disabled=|hidden=)|\$Text\.remove|\$Node\.remove|\$DocumentFragment\.(append|prepend|replaceChildren))$/;
const LATE = /^(click|dblclick|input|submit|scroll|wheel|contextmenu|resize|hashchange|popstate|message|load|copy|cut|paste|(mouse|pointer|key|touch|drag|animation|transition)\w*)$/;

export function effects(P) {
    const { M } = P, K = M.consts, F = P.flow, ALL = "*";
    const hooks = M.classes.some((c) => ["toString", "equals", "hashCode"].some((n) => c[3][n] !== undefined));
    const methods = new Map(); M.classes.forEach((c) => { for (const [n, i] of Object.entries(c[3])) (methods.get(n) ?? methods.set(n, []).get(n)).push(i); });
    /** The collections a value may be: their places, or null when they are not all known. */
    const sites = (v) => { const a = F.atomsOf(v); if (!a) return null; const out = []; for (const { k, x, i } of a) { if (k === "Null") continue; if ((k !== "L" && k !== "M") || F.gone.has(i)) return null; out.push(k + x); } return out; };
    // What is told of the focus: only when some listener could hear it.
    const types = new Set(), heard = []; let blur = false;
    for (const f of all(P)) f.code.forEach((x, i) => { if (x.o !== "CallNative" || !/\.addEventListener$/.test(M.natives[x.a]) || !f.sets[i]) return; const s = f.sets[i].s, t = F.texts(s[s.length - 2]); if (!t || !t.every((n) => LATE.test(n))) { blur = true; heard.push(s[s.length - 1]); } });

    // ---- What a stretch of instructions does itself: {change, shrink: Sets of places or "*", store: Set, calls: Set, any}
    const none = () => ({ change: new Set(), shrink: new Set(), store: new Set(), calls: new Set(), any: false });
    const plain = (v) => { const a = F.atomsOf(v); return !hooks || (a && a.every(({ k }) => !["O", "R", "N", "L", "M", "Q", "L*", "M*", "Q*"].includes(k))); };
    const callsOf = (e, v) => { const a = F.atomsOf(v); if (!a) { e.any = true; return; } for (const { k, x } of a) if (k === "F") e.calls.add(x); else if (k === "F*") e.any = true; };
    const act = (f, i, e) => {
        const x = f.code[i], s = f.sets[i]?.s; if (!s) return; const at = (d) => s[s.length - 1 - d];
        const change = (v, shrink) => { const l = sites(v); if (!l) { e.change.add(ALL); if (shrink) e.shrink.add(ALL); } else for (const p of l) { e.change.add(p); if (shrink) e.shrink.add(p); } };
        switch (x.o) {
            case "StoreGlobal": e.store.add(`g${x.a}`); break;
            case "StoreUpvalue": e.store.add(F.origin(f, x.a)); break;
            case "StoreLocal": if (f.cells.includes(x.a)) e.store.add(`${f.index}:${x.a}`); break;
            case "CreateLocalReference": e.store.add(`${f.index}:${x.a}`); break;
            case "CreateGlobalReference": e.store.add(`g${x.a}`); break;
            case "CreateUpvalueReference": e.store.add(F.origin(f, x.a)); break;
            case "StoreReference": case "StoreReferenceDiscard": { const r = at(1); if (!r?.ref) { e.change.add(ALL); e.any = true; } else if (r.on !== undefined) change(r.on, false); break; }
            case "SetIndex": change(at(2), false); if (!plain(at(1))) e.any = true; break;
            case "AppendChildren": change(at(1), false); break;
            case "CallFlet": e.calls.add(x.a); break;
            case "CallValue": callsOf(e, at(x.b)); break;
            case "Equal": case "NotEqual": if (!plain(at(0)) && !plain(at(1))) e.any = true; break;
            case "CallObjectMethod": case "CallNativeMethod": {
                const n = K[x.a], r = at(x.b), a = F.atomsOf(r);
                if (!a) { for (const m of methods.get(n) ?? []) e.calls.add(m); if (LIST.has(n) || MAP.has(n)) { e.change.add(ALL); e.shrink.add(ALL); } e.any = true; break; }
                for (const { k, x: y } of a) {
                    if (k === "O") { const m = M.classes[y][3][n]; if (m !== undefined) e.calls.add(m); else e.any = true; }
                    else if (k === "L" || k === "M") { if ((k === "L" ? LIST : MAP).has(n)) change(r, SHRINK.has(n)); if (CALLS.has(n)) for (let d = 0; d < x.b; d++) callsOf(e, at(d)); if (!plain(at(0)) && ["contains", "indexOf", "remove", "containsKey", "get", "set"].includes(n)) e.any = true; }
                    else if (["L*", "M*"].includes(k)) { e.change.add(ALL); e.shrink.add(ALL); e.any = true; }
                    else if (!["Null", "String", "S", "Int", "Float", "Bool", "Error"].includes(k)) e.any = true;
                }
                break;
            }
            case "GetNativeProperty": { const a = F.atomsOf(at(0)); if (!a || a.some(({ k }) => k === "O")) for (const m of methods.get(K[x.a]) ?? []) e.calls.add(m); break; } // a method without arguments
            case "GetIndex": if (!plain(at(0))) e.any = true; break;
            case "CallNative": {
                const id = M.natives[x.a];
                if (id === "std.str" || id === "std.print") { for (let d = 0; d < x.b; d++) if (!plain(at(d))) e.any = true; }
                else if (MOVES.test(id)) { if (blur) for (const v of heard) callsOf(e, v); }
                else if (!QUIET.test(id)) e.any = true;
                break;
            }
            case "CreateFuture": case "CompleteFuture": case "CompletedFuture": case "FutureThen": break; // what waits runs later
            default: break;
        }
    };
    const own = new Map(all(P).map((f) => { const e = none(); f.code.forEach((_, i) => act(f, i, e)); return [f, e]; }));
    // Through the calls, to the fixed point.
    for (let again = true; again; ) { again = false; for (const e of own.values()) for (const c of e.calls) { const g = own.get(P.funcs[c]); if (g === e) continue; for (const k of ["change", "shrink", "store"]) for (const p of g[k]) if (!e[k].has(p)) { e[k].add(p); again = true; } if (g.any && !e.any) { e.any = true; again = true; } } }
    const reach = (f, from, to) => { const e = none(); for (let i = from; i < to; i++) act(f, i, e); for (const c of [...e.calls]) { const g = own.get(P.funcs[c]); for (const k of ["change", "shrink", "store"]) for (const p of g[k]) e[k].add(p); if (g.any) e.any = true; } return e; };
    /** Whether one of the places may be changed (or lose something) by `e`. */
    const hits = (e, places, kind = "change") => e.any || e[kind].has(ALL) || places.some((p) => e[kind].has(p));
    const whole = none(); for (const e of own.values()) { for (const p of e.shrink) whole.shrink.add(p); if (e.any) whole.any = true; }

    // ---- Loops
    const versioned = new Set(); let unknown = false;
    // A list taken out of its variable, which gets a new one: `batch = queue; queue = []; for (x of batch)`. Whoever reads the variable
    // from then on reads the new one, when nothing else ever held the old one.
    const freshStore = (f, i) => { let k = i - 1; const c = f.code; if (c[k]?.o === "LoadLocal" && c[k - 1]?.o === "StoreLocal" && c[k].a === c[k - 1].a && !f.cells.includes(c[k].a) && c.filter((x) => x.o === "LoadLocal" && x.a === c[k].a).length === 1) k -= 2; if (c[k]?.o === "CheckType") k--; return c[k]?.o === "CreateList"; };
    const taken = (f, i) => { // the iterated local's store is `LoadGlobal g; StoreLocal b`, then `StoreGlobal g` of a fresh list, up to i
        const c = f.code, load = c[i - 1]; if (load?.o !== "LoadLocal") return null;
        let b = load.a, k = i - 2; if (c[k]?.o === "StoreLocal" && c[k].a === b && c[k - 1]?.o === "LoadLocal") { b = c[k - 1].a; k -= 2; }
        const names = new Set([b, load.a]); let stored = null;
        for (; k >= 0; k--) { const x = c[k]; if (["LoadConstant", "CreateList", "CheckType", "LoadLocal"].includes(x.o)) continue; if (x.o === "StoreGlobal" && stored === null) { stored = x.a; continue; } if (x.o === "StoreLocal" && !names.has(x.a)) continue; if (x.o === "StoreLocal" && x.a === b && c[k - 1]?.o === "LoadGlobal" && c[k - 1].a === stored) break; return null; }
        if (k < 0 || stored === null || f.cells.some((s) => names.has(s))) return null;
        for (const g of all(P)) for (let j = 0; j < g.code.length; j++) { const x = g.code[j]; if (x.o === "CreateGlobalReference" && x.a === stored) return null; if (x.o === "StoreGlobal" && x.a === stored && !freshStore(g, j)) return null; }
        const own1 = F.facts(`g${stored}`); if (!own1 || own1.top) return null;
        if (F.held(own1, `g${stored}`)) return null; // something else holds one of them
        return { g: stored, names };
    };
    for (const f of all(P)) f.code.forEach((x, i) => {
        if (x.o !== "GetIterationVersion" || !f.sets[i]) return;
        const c = f.code, v = f.sets[i].s.at(-1), places = sites(v), kept = c[i + 1], count = c.findIndex((y, j) => j > i && y.o === "GetIterationCount" && c[j - 1].o === kept?.o.replace("Store", "Load") && c[j - 1].a === kept?.a);
        // The loop is what stands from the place its last turn jumps back to, up to that jump: the code comes from structured source.
        let end = c.length, head = i + 1;
        const asks = (y, j) => y.o.startsWith("GetIteration") && c[j - 1].o === kept.o.replace("Store", "Load") && c[j - 1].a === kept.a;
        for (let last = count; last >= 0; ) {
            for (let k = c.length - 1; k > last; k--) if (c[k].o === "Jump" && c[k].a > i && c[k].a <= last) { if (last === count) head = c[k].a; end = k + 1; break; }
            // One that goes by several at a time is followed by another for those left, which asks with the same version.
            const more = c.findIndex((y, j) => j >= end && ((y.o === kept.o && y.a === kept.a) || asks(y, j)));
            last = more >= 0 && asks(c[more], more) ? more : -1;
        }
        if (places && count >= 0 && new Set(places.map((p) => p[0])).size === 1) {
            const e = reach(f, head, end); let safe = !hits(e, places);
            if (!safe && !e.any && !e.change.has(ALL)) { const t = taken(f, i); safe = t !== null && c.slice(i, end).every((y, k) => !(["CallObjectMethod", "CallNativeMethod", "SetIndex", "StoreReference", "StoreReferenceDiscard"].includes(y.o) && direct(f, i + k, places, t.g))); }
            if (safe) { x.safe = true; for (let k = i; k < end; k++) if (/^GetIteration/.test(c[k].o) && c[k - 1].o === kept.o.replace("Store", "Load") && c[k - 1].a === kept.a) c[k].safe = true; return; }
        }
        if (places) places.forEach((p) => versioned.add(p)); else unknown = true;
    });
    // Whether the loop's own code changes one of the places by another way than the variable `g`.
    function direct(f, i, places, g) { const e = none(); act(f, i, e); e.calls.clear(); if (!hits(e, places)) return false; const x = f.code[i]; for (let k = i - 1; k >= 0 && k > i - 6; k--) if (f.code[k].o === "LoadGlobal" && f.code[k].a === g) return false; return true; }
    for (const f of all(P)) f.code.forEach((x, i) => { if (/^Call(Object|Native)Method$/.test(x.o) && ["sort", "sorted"].includes(K[x.a]) && x.b > 0 && f.sets[i]) { const l = sites(f.sets[i].s.at(-1 - x.b)); if (l) l.forEach((p) => versioned.add(p)); else unknown = true; } });
    P.versioned = (v) => { const l = sites(v); return l === null ? unknown || versioned.size > 0 : l.some((p) => versioned.has(p)); };
    P.loops = { versioned, unknown };

    // ---- What is there: facts that hold at an instruction whatever way led to it.
    //   "k|<map>|<key>": the Map has the key; "i|<list>|<n>": n is a place of the List, or -1; "n|<n>": n is not below 0.
    const place = (f, x) => { // a variable that only its own function changes, or a global
        if (x?.o === "LoadGlobal") return `g${x.a}`;
        if (x?.o === "LoadLocal") { if (!f.cells.includes(x.a)) return `l${x.a}`; const p = `${f.index}:${x.a}`; return fixed(p) ? p : null; }
        if (x?.o === "LoadUpvalue") { const p = F.origin(f, x.a); return p && (p[0] === "g" || fixed(p)) ? p : null; }
        return null;
    };
    const stores = new Map(); for (const f of all(P)) for (const x of f.code) { const p = x.o === "StoreLocal" || x.o === "CreateLocalReference" ? `${f.index}:${x.a}` : x.o === "StoreUpvalue" || x.o === "CreateUpvalueReference" ? F.origin(f, x.a) : null; if (p) stores.set(p, (stores.get(p) ?? 0) + (x.o.startsWith("Create") ? 9 : 1)); }
    const fixed = (p) => { const [f, s] = p.split(":").map(Number); return f >= 0 && s < P.funcs[f].params && !stores.has(p); }; // a parameter that stays as it was given
    for (const f of all(P)) {
        const c = f.code, n = c.length; if (!c.some((x) => ["GetIndex", "CallNativeMethod"].includes(x.o)) || !f.sets.length) continue;
        const target = new Set(c.flatMap((x) => (JUMPS.has(x.o) ? [x.a] : []))), IN = new Array(n), whose = new Map(); // a fact -> the collection's places
        const straight = (i, k) => { for (let j = i - k + 1; j <= i; j++) if (target.has(j)) return false; return true; };
        const meet = (i, s) => { if (i >= n) return false; if (!IN[i]) { IN[i] = new Set(s); return true; } let ch = false; for (const x of IN[i]) if (!s.has(x)) { IN[i].delete(x); ch = true; } return ch; };
        const name = (map, key, l, kind) => { if (!map || !key || !l) return null; const k = `${kind}|${map}|${key}`; whose.set(k, [...new Set([...(whose.get(k) ?? []), ...l])]); return k; };
        const work = [0]; meet(0, new Set());
        while (work.length) {
            const i = work.pop(); if (i >= n || !f.sets[i]) continue;
            const x = c[i], s = f.sets[i].s, out = new Set(IN[i]); let yes = null, no = null;
            // What the instruction may undo.
            const e = none(); act(f, i, e);
            if (e.calls.size) for (const q of [...e.calls]) { const g = own.get(P.funcs[q]); for (const k of ["change", "shrink", "store"]) for (const p of g[k]) e[k].add(p); if (g.any) e.any = true; }
            const lost = x.o === "StoreLocal" || x.o === "CreateLocalReference" ? `l${x.a}` : null;
            for (const k of [...out]) { const [kind, a, b] = k.split("|"); if (e.any || e.store.has(a) || e.store.has(b) || a === lost || b === lost || (kind !== "n" && hits(e, whose.get(k), kind === "i" ? "change" : "shrink"))) out.delete(k); }
            // What it makes sure.
            if (x.o === "JumpIfFalse") {
                const not = c[i - 1]?.o === "Not", j = not ? i - 2 : i - 1, q = c[j];
                if (straight(i, 3) && /^Call(Native|Object)Method$/.test(q?.o) && K[q.a] === "containsKey" && q.b === 1) { const k = name(place(f, c[j - 2]), place(f, c[j - 1]), sites(f.sets[j]?.s.at(-2)), "k"); if (not) no = k; else yes = k; }
                if (straight(i, 3) && !not && q?.o === "GreaterOrEqual" && c[j - 1].o === "LoadConstant" && K[c[j - 1].a] === 0) { const p = place(f, c[j - 2]); if (p) yes = `n|${p}`; }
            }
            if ((x.o === "StoreReferenceDiscard" || x.o === "StoreReference") && c[i - 2]?.o === "CreateIndexReference" && straight(i, 4)) { const k = name(place(f, c[i - 4]), place(f, c[i - 3]), sites(s.at(-2)?.on), "k"); if (k && F.atomsOf(s.at(-2).on).every((a) => a.k === "M")) out.add(k); }
            if (/^Call(Native|Object)Method$/.test(x.o) && K[x.a] === "set" && x.b === 2 && straight(i, 3)) { const k = name(place(f, c[i - 3]), place(f, c[i - 2]), sites(s.at(-3)), "k"); if (k && F.atomsOf(s.at(-3)).every((a) => a.k === "M")) out.add(k); }
            if (x.o === "StoreLocal" && !f.cells.includes(x.a) && /^Call(Native|Object)Method$/.test(c[i - 1]?.o) && K[c[i - 1].a] === "indexOf" && c[i - 1].b === 1 && straight(i, 3)) { const l = sites(f.sets[i - 1]?.s.at(-2)), p = place(f, c[i - 3]); if (p !== `l${x.a}`) { const k = name(p, `l${x.a}`, l, "i"); if (k && F.atomsOf(f.sets[i - 1].s.at(-2)).every((a) => a.k === "L")) out.add(k); } }
            // What is read with it.
            const has = (map, key, kind) => { const m = place(f, map), k = place(f, key); return m && k && IN[i].has(`${kind}|${m}|${k}`) && (kind !== "i" || IN[i].has(`n|${k}`)); };
            x.sure = straight(i, 2) && ((x.o === "GetIndex" && has(c[i - 2], c[i - 1], "k")) || (/^Call(Native|Object)Method$/.test(x.o) && K[x.a] === "removeAt" && has(c[i - 2], c[i - 1], "i")));
            if (["Return", "Throw", "Halt"].includes(x.o)) continue;
            const to = (j, k) => { const o = k ? new Set(out).add(k) : out; if (meet(j, o)) work.push(j); };
            if (x.o === "EnterTry") { if (meet(x.a, new Set())) work.push(x.a); }
            else if (JUMPS.has(x.o) && x.known !== true) to(x.a, no);
            if (x.o !== "Jump" && x.known !== false) to(i + 1, yes);
        }
    }
    // A place of a List that never gets shorter, below the length it is made with.
    for (const f of all(P)) f.code.forEach((x, i) => {
        if (x.o !== "GetIndex" || x.sure || !f.sets[i]) return;
        const list = f.sets[i].s.at(-2), l = sites(list), ns = F.atomsOf(f.sets[i].s.at(-1)); if (!l?.length || !ns?.length || whole.any || whole.shrink.has(ALL) || F.atomsOf(list).some((a) => a.k !== "L")) return;
        const least = Math.min(...l.map((p) => (whole.shrink.has(p) ? 0 : F.least(p.slice(1)))));
        x.sure = ns.every(({ k, x: n }) => k === "Int" && typeof n === "number" && n >= 0 && n < least);
        // list[list.length - 1]
        const c = f.code, a = place(f, c[i - 5]), b = place(f, c[i - 4]);
        if (!x.sure && least > 0 && c[i - 1].o === "Subtract" && c[i - 2].o === "LoadConstant" && K[c[i - 2].a] === 1 && c[i - 3].o === "GetNativeProperty" && K[c[i - 3].a] === "length" && a && a === b) x.sure = x.last = true;
    });
    return P;
}
