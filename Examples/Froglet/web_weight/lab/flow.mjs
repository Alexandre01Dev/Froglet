// flow.mjs: which values can arrive where, followed through the whole program (a prototype).
//
//   import { flow } from "./flow.mjs"; flow(P, {exported}) -> P, each function with IN (types in front of each instruction),
//   void (it only ever gives null) and sets (IN's values themselves)
//
// No declared type is trusted: a value is a set of what the program itself makes ("Int", the list made at one place, the
// function written at another, an object of one class), and a list holds what is ever put in it. What leaves for code that
// cannot be followed (a native that keeps it, a member of an unknown value) may be changed there: from then on its inside is
// not known. So `List<Int> a` whose alias takes a String is a list of Int and String here, whatever its type says.
import { JUMPS } from "./ir.mjs";
import { bare, COLLECTIONS, DOM, MEMBERS, nullable, passes, setAbove } from "./types.mjs";

const all = (P) => [P.top, ...P.funcs];
const ends = new Set(["Return", "Throw", "Halt"]);

export function flow(P, { exported = [] } = {}) {
    const { M } = P, K = M.consts, types = M.types ?? [];
    all(P).forEach((f, x) => { f.index = x - 1; f.parent = undefined; });
    for (const f of all(P)) for (const c of f.code) if (c.o === "MakeClosure") { const g = P.funcs[c.a]; g.parent = g.parent === undefined || g.parent === f ? f : null; g.closure = true; }
    setAbove(M);

    // ---- Values: TOP (anything) or a set of atoms, each set made once.
    const atoms = [], atomId = new Map(), sets = new Map(), pairs = new Map();
    const atom = (kind, x) => { const k = x === undefined ? kind : `${kind}:${x}`; let i = atomId.get(k); if (i === undefined) { atomId.set(k, (i = atoms.length)); atoms.push({ k: kind, x, i }); } return i; };
    const TOP = { top: true, n: -1, ids: [] };
    const make = (ids) => { const k = ids.join(); let s = sets.get(k); if (!s) sets.set(k, (s = { ids, n: sets.size })); return s; };
    const one = (kind, x) => make([atom(kind, x)]);
    const NULL = one("Null"), INT = one("Int"), STRING = one("String"), BOOL = one("Bool"), FLOAT = one("Float"), ERROR = one("Error");
    const join = (a, b) => {
        if (a === b || b === undefined) return a; if (a === undefined) return b;
        if (a.top || b.top) return TOP;
        const k = a.n < b.n ? `${a.n}_${b.n}` : `${b.n}_${a.n}`; let r = pairs.get(k);
        if (!r) {
            let ids = [...new Set([...a.ids, ...b.ids])];
            // Some texts are known by their letters ("S"): a few of them, or any text.
            const texts = ids.filter((i) => atoms[i].k === "S"); if (texts.length > 24 || (texts.length && ids.some((i) => atoms[i].k === "String"))) ids = [...ids.filter((i) => atoms[i].k !== "S" && atoms[i].k !== "String"), atomId.get("String")];
            pairs.set(k, (r = make(ids.sort((x, y) => x - y))));
        }
        return r;
    };
    const has = (v, kind) => !v || v.top || v.ids.some((i) => atoms[i].k === kind || (kind === "String" && atoms[i].k === "S"));
    const only = (v, f) => (v && !v.top ? make(v.ids.filter((i) => f(atoms[i]))) : v);

    // ---- Facts: what each place of the program can hold.
    const facts = new Map(), readers = new Map(), open = new Set(), queue = new Set(all(P));
    let now = null;
    const fact = (place) => { let r = readers.get(place); if (!r) readers.set(place, (r = new Set())); r.add(now); return facts.get(place); };
    const learn = (place, v) => {
        if (v === undefined) return;
        const was = facts.get(place), is = join(was, v);
        if (is === was) { if (was.top) escape(v); return; } // unknown code reads this place too
        facts.set(place, is);
        for (const f of readers.get(place) ?? []) queue.add(f);
        if (is.top && was) escape(was); if (is.top && v !== TOP) escape(v);
        if (open.has(place)) escape(v);
    };
    // What unknown code holds: it may put anything in a list, call a function with anything, read an object's fields.
    const gone = new Set();
    const lose = (place) => { if (open.has(place)) return; open.add(place); const v = facts.get(place); if (v) escape(v); };
    const escape = (v) => {
        if (!v || v.top) return;
        for (const i of v.ids) {
            if (gone.has(i)) continue; const a = atoms[i];
            if (!["L", "M", "F", "O", "R", "N", "Q"].includes(a.k)) continue;
            gone.add(i);
            if (a.k === "L") learn(`L${a.x}`, TOP);
            else if (a.k === "M") { learn(`K${a.x}`, TOP); learn(`V${a.x}`, TOP); }
            else if (a.k === "Q") { learn(`A${a.x}`, TOP); learn(`B${a.x}`, TOP); }
            else if (a.k === "F") { const g = P.funcs[a.x]; for (let p = 0; p < g.params; p++) learn(`p${a.x}.${p}`, TOP); lose(`r${a.x}`); }
            else if (a.k === "O") M.classes[a.x][2].forEach((_, j) => lose(`c${a.x}.${j}`));
            else if (a.k === "R") M.records[a.x][1].forEach((_, j) => lose(`d${a.x}.${j}`));
            else M.enums[a.x][2].forEach((n, k) => { for (let j = 0; j < n; j++) lose(`n${a.x}.${k}.${j}`); });
        }
    };

    // ---- Types
    const CLASS = new Map(M.classes.map((c, i) => [c[0], i])), RECORD = new Map(M.records.map((r, i) => [r[3], i])), ENUM = new Map(M.enums.map((e, i) => [e[0], i]));
    const belowOf = new Map(), below = (t) => { if (!belowOf.has(t)) belowOf.set(t, M.classes.flatMap((c, i) => (c[0] === t || c[1].includes(t) ? [i] : []))); return belowOf.get(t); };
    const HOST = new Set(["Element", "Node", "Text", "Document", "DocumentFragment", "Event", "Window", "DOMRect", "Json", "DOMTokenList", "CSSStyleDeclaration"]), COLLECTION = new RegExp(`^(${COLLECTIONS.join("|")})(<|$)`);
    const byType = new Map();
    /** Any value of a type, its inside unknown. */
    const ofType = (t) => {
        if (t === undefined || t === null) return TOP;
        if (byType.has(t)) return byType.get(t);
        let v = TOP;
        if (nullable(t) && t !== "Any?") { const x = ofType(t.slice(0, -1)); v = x.top ? TOP : join(x, NULL); }
        else if (t === "Int" || t === "String" || t === "Bool" || t === "Float") v = one(t);
        else if (t === "Void" || t === "Null") v = NULL;
        else if (/^List(<|$)/.test(t)) v = one("L*"); else if (/^Map(<|$)/.test(t)) v = one("M*"); else if (t.startsWith("fun(") || t === "Function") v = one("F*"); else if (/^Future(<|$)/.test(t)) v = one("W");
        else if (COLLECTION.test(t) && !below(t).length) v = one("Q*", COLLECTION.exec(t)[1]);
        else if (t[0] === "\x1f") { const i = RECORD.get(t.slice(0, t.indexOf("\x1e"))); v = i === undefined ? TOP : one("R", i); }
        else if (t === "Error") v = below("Error").reduce((a, i) => join(a, one("O", i)), ERROR);
        else if (below(t).length) v = below(t).reduce((a, i) => join(a, one("O", i)), undefined);
        else if (ENUM.has(t)) v = one("N", ENUM.get(t));
        else if (HOST.has(t)) v = one("H", t);
        byType.set(t, v);
        return v;
    };
    const nameOf = (a) => { switch (a.k) { case "L": case "L*": return "List"; case "M": case "M*": return "Map"; case "Q": return a.x.split("@")[0]; case "Q*": return a.x; case "F*": return "Function"; case "F": return `fun(${Array(P.funcs[a.x].params).fill("Any").join(", ")})`; case "W": return "Future"; case "O": return M.classes[a.x][0]; case "R": return `${M.records[a.x][3]}\x1e`; case "N": return M.enums[a.x][0]; case "H": return a.x; case "S": return "String"; default: return a.k; } };
    const names = new Map(); // a set -> its type's name, null when it has none
    const typeName = (v) => {
        if (!v || v.top || !v.ids.length) return null;
        if (names.has(v)) return names.get(v);
        const some = v.ids.map((i) => atoms[i]).filter((a) => a.k !== "Null"), q = some.length < v.ids.length ? "?" : "";
        let t = null;
        if (!some.length) { names.set(v, "Null"); return "Null"; }
        if (some.every((a) => a.k === "F" || a.k === "F*")) { const g = some.map((a) => (a.k === "F" ? P.funcs[a.x] : null)); t = g.every((x) => x && x.params === g[0].params) ? `fun(${Array(g[0].params).fill("Any").join(", ")})` : "Function"; }
        else if (some.every((a) => a.k === "R")) t = some.length === 1 ? M.records[some[0].x][3] : null;
        else {
            const n = [...new Set(some.map(nameOf))];
            if (n.length === 1) t = n[0];
            else if (some.every((a) => a.k === "O")) { const up = [M.classes[some[0].x][0], ...M.classes[some[0].x][1]].filter((c) => some.every((a) => M.classes[a.x][0] === c || M.classes[a.x][1].includes(c))); t = up.sort((x, y) => below(x).length - below(y).length)[0] ?? null; }
            else if (some.every((a) => a.k === "O" || a.k === "Error") && some.every((a) => a.k === "Error" || M.classes[a.x][1].includes("Error"))) t = "Error";
            else if (some.every((a) => a.k === "H" && ["Element", "Text", "Node", "DocumentFragment", "Document"].includes(a.x))) t = "Node";
        }
        names.set(v, t && (q && t.startsWith("fun(") ? `(${t})?` : t + q));
        return names.get(v);
    };
    // The two types of a Result<T, E>.
    const two = (t) => { let d = 0; for (let i = 7; i < t.length; i++) { const c = t[i]; if (c === "<" || c === "(") d++; else if (c === ">" || c === ")") d--; else if (c === "," && d === 0) return [t.slice(7, i), t.slice(i + 1, -1).trim()]; } return ["Any?", "Any?"]; };
    const isResult = (a, b) => a.k === "N" && M.enums[a.x][0] === "Result" && /^Result(<|$)/.test(b);
    /** What of `v` passes the check of `t`: an Int becomes a Float there. */
    const narrow = (v, t) => {
        if (v === undefined || t === "Any?") return v;
        if (v.top) return ofType(t);
        const b = bare(t);
        let out = make(v.ids.filter((i) => (atoms[i].k === "Null" ? nullable(t) || t === "Void" || t === "Null" : passes(nameOf(atoms[i]), b) || isResult(atoms[i], b) || (atoms[i].k === "R" && b[0] === "\x1f" && b.startsWith(M.records[atoms[i].x][3] + "\x1e")) || (atoms[i].k === "H" && b === "Node") || (atoms[i].k === "H" && atoms[i].x === "Node" && HOST.has(b)))));
        if (/^Float/.test(b) && has(v, "Int")) out = join(only(out, (a) => a.k !== "Int"), FLOAT);
        if (v.ids.some((i) => atoms[i].k === "H" && atoms[i].x === "Node") && HOST.has(b) && b !== "Node") out = join(only(out, (a) => a.k !== "H"), one("H", b));
        return out;
    };
    const canFail = (v, t) => v && (v.top ? t !== "Any?" : v.ids.some((i) => { const a = atoms[i]; if (a.k === "Null") return !(nullable(t) || t === "Void" || t === "Null"); if (/^Float/.test(t) && a.k === "Int") return true; if (isResult(a, bare(t))) return two(bare(t)).some((u, k) => canFail(facts.get(`n${a.x}.${k}.0`), u)); if (a.k === "R" && t[0] === "\x1f") return !t.startsWith(M.records[a.x][3] + "\x1e"); return !passes(nameOf(a), bare(t)); }));

    // ---- Where captured variables live, and what fields start with.
    const origin = (f, up) => { for (let g = f, u = up; g?.parent; ) { const [kind, slot] = g.caps[u]; if (kind === 0) return `${g.parent.index}:${slot}`; if (kind !== 1) return `g${slot}`; g = g.parent; u = slot; } return null; };
    const ofConst = (v) => (v === null ? NULL : typeof v === "string" ? one("S", v) : typeof v === "boolean" ? BOOL : typeof v === "number" || v.I !== undefined ? INT : v.F !== undefined ? FLOAT : one("Y"));
    M.classes.forEach((c, x) => c[2].forEach((d, i) => { const s = `c${x}.${i}`; if (d[2] === 1) { learn(s, one("L", s)); learn(`L${s}`, make([])); } else if (d[2] === 2) { learn(s, one("M", s)); } else learn(s, d[2] ? one("Q", `${COLLECTIONS[d[2] - 3]}@${s}`) : ofConst(d[1])); }));
    const methods = new Map(); // name -> [class, function]
    M.classes.forEach((c, x) => { for (const [n, i] of Object.entries(c[3])) (methods.get(n) ?? methods.set(n, []).get(n)).push([x, i]); });
    // What the runtime itself may call: how an object shows, what it is equal to, its key.
    for (const n of ["toString", "equals", "hashCode"]) for (const [x, i] of methods.get(n) ?? []) { learn(`p${i}.0`, one("O", x)); for (let p = 1; p < P.funcs[i].params; p++) learn(`p${i}.${p}`, TOP); }
    for (const n of exported) { const i = P.funcs.findIndex((f) => f.name === n); if (i >= 0) { for (let p = 0; p < P.funcs[i].params; p++) learn(`p${i}.${p}`, TOP); lose(`r${i}`); } }
    for (const i of M.errors ?? []) learn(`p${i}.0`, ofType("Error"));

    const MAPS = /^(SortedMap|PersistentMap)/;
    // ---- One function, from its first instruction to its fixed point.
    const run = (f) => {
        now = f;
        const c = f.code, n = c.length, IN = (f.sets = new Array(n)), cell = new Set(f.cells), at = (s) => `${f.index}:${s}`, here = (i) => `${f.index}_${i}`;
        const param = (i) => { const v = fact(`p${f.index}.${i}`), t = f.pt[i]; return t !== undefined && t >= 0 ? narrow(v, types[t]) : v; };
        const start = { l: Array.from({ length: f.locals }, (_, i) => (i < f.params ? param(i) : NULL)), s: [], t: [] };
        // A captured variable starts as null only where something may read it before it is set.
        for (const s of f.cells) if (s < f.params) learn(at(s), param(s)); else { const first = c.find((x) => (x.a === s && ["LoadLocal", "StoreLocal", "CreateLocalReference"].includes(x.o)) || (x.o === "MakeClosure" && P.funcs[x.a].caps.some(([k, y]) => k === 0 && y === s))); if (first?.o !== "StoreLocal") learn(at(s), NULL); }
        if (start.l.slice(0, f.params).some((v) => v === undefined)) { f.IN = []; f.sets = []; return; } // nobody calls it (yet)
        const meet = (i, st) => {
            const old = IN[i];
            if (!old) { IN[i] = { l: st.l.slice(), s: st.s.slice(), t: st.t.slice() }; return true; }
            let ch = false;
            for (const k of ["l", "s"]) for (let j = 0; j < old[k].length; j++) { const a = old[k][j], b = st[k][j]; if (a === b || b === undefined) continue; if (a?.ref || b?.ref) continue; const t = join(a, b); if (t !== a) { if (t.top) { escape(a); escape(b); } old[k][j] = t; ch = true; } }
            return ch;
        };
        /** A call of a function that is known: what it is given, what it gives. */
        const enter = (i, args) => { const g = P.funcs[i]; if (g.params !== args.length) return undefined; args.forEach((a, p) => learn(`p${i}.${p}`, a)); const r = fact(`r${i}`); return g.rt >= 0 && r ? narrow(r, types[g.rt]) : r; };
        const callClosure = (g, args) => { if (!g) return undefined; if (g.top || has(g, "F*")) { args.forEach(escape); return TOP; } let r; for (const x of g.ids) if (atoms[x].k === "F") r = join(r, enter(atoms[x].x, args)); return r; };
        const inside = (v) => { let r; if (!v || v.top) return v; for (const x of v.ids) { const a = atoms[x]; r = join(r, a.k === "L" ? fact(`L${a.x}`) : a.k === "M" ? fact(`K${a.x}`) : a.k === "Q" ? join(fact(`A${a.x}`), a.x.startsWith("SlotMap") ? INT : undefined) : a.k === "String" || a.k === "S" ? STRING : a.k === "Null" ? undefined : TOP); } return r; };
        const valueIn = (v) => { let r; if (!v || v.top) return v; for (const x of v.ids) { const a = atoms[x]; r = join(r, a.k === "M" ? fact(`V${a.x}`) : a.k === "Q" ? fact(`${MAPS.test(a.x) ? "B" : "A"}${a.x}`) : a.k === "L" ? fact(`L${a.x}`) : a.k === "String" || a.k === "S" ? STRING : a.k === "Null" ? undefined : TOP); } return r; };
        const list = (i, v) => { const s = here(i); if (v) learn(`L${s}`, v); return one("L", s); };
        const storeIn = (r, k, v) => { if (!r || r.top) { escape(v); escape(k); return; } for (const x of r.ids) { const a = atoms[x]; if (a.k === "L") learn(`L${a.x}`, v); else if (a.k === "M") { learn(`K${a.x}`, k); learn(`V${a.x}`, v); } else if (a.k === "Q") { if (MAPS.test(a.x)) { learn(`A${a.x}`, k); learn(`B${a.x}`, v); } else learn(`A${a.x}`, v); } else { escape(v); escape(k); } } };
        const member = (i, r, name, args, prop) => {
            if (r === undefined) return undefined;
            const lost = () => { args.forEach(escape); return TOP; };
            const methodOf = () => { for (const [x, m] of methods.get(name) ?? []) enter(m, [one("O", x), ...args]); };
            if (r.top) { methodOf(); return lost(); }
            let out;
            for (const x of r.ids) {
                const a = atoms[x]; let g;
                if (a.k === "Null") continue; // an error
                if (a.k === "String" || a.k === "S") g = name === "split" || name === "chars" ? list(i, STRING) : MEMBERS[name] ? ofType(MEMBERS[name]) : ["charAt", "padStart", "padEnd", "trimStart", "trimEnd", "toString", "value"].includes(name) ? STRING : lost();
                else if (a.k === "Int" || a.k === "Float") g = name === "toFixed" || name === "toString" ? STRING : name === "abs" ? one(a.k) : name === "isNaN" ? BOOL : lost();
                else if (a.k === "Error") g = prop && (name === "code" || name === "message") ? STRING : lost();
                else if (a.k === "L") {
                    const e = fact(`L${a.x}`);
                    switch (name) {
                        case "length": case "indexOf": case "count": g = INT; if (name === "count" && args[0]) callClosure(args[0], [e]); break;
                        case "isEmpty": case "contains": case "any": case "all": case "remove": g = BOOL; if (name === "any" || name === "all") callClosure(args[0], [e]); break;
                        case "add": learn(`L${a.x}`, args[0]); g = NULL; break;
                        case "insert": learn(`L${a.x}`, args[1]); g = NULL; break;
                        case "resize": learn(`L${a.x}`, args[1]); g = NULL; break;
                        case "addAll": learn(`L${a.x}`, inside(args[0])); g = NULL; break;
                        case "first": case "last": case "pop": case "removeAt": g = name === "pop" || name === "removeAt" || name === "last" || name === "first" ? e : TOP; break;
                        case "find": callClosure(args[0], [e]); g = join(e, NULL); break;
                        case "clear": case "truncate": case "reverse": g = NULL; break;
                        case "sort": if (args[0]) callClosure(args[0], [e, e]); g = NULL; break;
                        case "sorted": if (args[0]) callClosure(args[0], [e, e]); g = list(i, e); break;
                        case "copy": case "toList": case "reversed": case "slice": g = list(i, e); break;
                        case "filter": case "where": callClosure(args[0], [e]); g = list(i, e); break;
                        case "map": { const v = callClosure(args[0], [e]); g = list(i, v); break; }
                        case "forEach": callClosure(args[0], [e]); g = NULL; break;
                        case "join": g = STRING; break;
                        default: escape(make([x])); g = lost();
                    }
                } else if (a.k === "M") {
                    const v = fact(`V${a.x}`), k = fact(`K${a.x}`);
                    switch (name) {
                        case "length": g = INT; break; case "isEmpty": case "containsKey": case "remove": g = BOOL; break;
                        case "get": g = join(v, args[1] ?? NULL); break; case "set": learn(`K${a.x}`, args[0]); learn(`V${a.x}`, args[1]); g = NULL; break; case "clear": g = NULL; break;
                        case "keys": g = list(i, k); break; case "values": g = list(i, v); break;
                        default: escape(make([x])); g = lost();
                    }
                } else if (a.k === "Q" || a.k === "Q*") {
                    const k = nameOf(a), known = a.k === "Q", me = make([x]), In = known ? fact(`A${a.x}`) : TOP, Va = known ? fact(`B${a.x}`) : TOP, put = (v, p = "A") => (known ? learn(p + a.x, v) : escape(v)), map = MAPS.test(k);
                    if (name === "length") g = INT; else if (name === "isEmpty") g = BOOL; else if (name === "clear") g = NULL;
                    else switch (name) {
                        case "insert": put(args[0]); g = INT; break; case "handleAt": g = INT; break;
                        case "add": put(args[0]); g = k === "PersistentList" ? me : BOOL; break;
                        case "contains": case "containsKey": g = BOOL; break;
                        case "remove": g = k === "PersistentMap" ? me : BOOL; break;
                        case "pushFront": case "pushBack": case "push": put(args[0]); g = NULL; break;
                        case "front": case "back": case "popFront": case "popBack": case "pop": case "peek": case "first": case "last": g = In; break;
                        case "set": if (map) { put(args[0]); put(args[1], "B"); g = k === "SortedMap" ? args[1] : me; } else { put(args[1]); g = k === "SlotMap" ? BOOL : me; } break;
                        case "removeAt": case "removeLast": g = me; break;
                        case "get": g = join(map ? Va : In, args[1] ?? NULL); break;
                        case "floor": case "ceiling": g = join(In, NULL); break;
                        case "toList": g = list(i, In); break;
                        default: escape(me); g = lost();
                    }
                } else if (a.k === "O") {
                    const m = M.classes[a.x][3][name], j = M.classes[a.x][2].findIndex((d) => d[0] === name);
                    if (j >= 0 && prop) g = fact(`c${a.x}.${j}`); else if (m !== undefined) g = enter(m, [make([x]), ...args]); else { escape(make([x])); g = lost(); }
                } else if (a.k === "R") { const j = M.records[a.x][1].indexOf(name); g = j >= 0 && prop ? fact(`d${a.x}.${j}`) : lost(); }
                else if (a.k === "H") g = ofNative(i, `${a.x === "Json" ? "std.json" : "std.dom"}.$${a.x}.${name}`, [make([x]), ...args]);
                else { if (a.k === "W" && name === "then" && args[0]) callClosure(args[0], [TOP]); g = lost(); }
                out = join(out, g);
            }
            if (out?.top) args.forEach(escape);
            return out;
        };
        const READS = new Set(["std.str", "std.print", "std.len", "std.typeOf", "std.Int", "std.Float", "std.Bool"]);
        const ofNative = (i, id, args) => {
            if (/\.(addEventListener|removeEventListener)$/.test(id)) { callClosure(args[2], [one("H", "Event")]); return NULL; }
            if (/\.(setTimeout|setInterval)$/.test(id)) { callClosure(args[0], []); return INT; }
            if (id === "std.dom.requestAnimationFrame") { callClosure(args[0], [FLOAT]); return INT; }
            if (id === "std.min" || id === "std.max" || id === "std.clamp") { const v = args.length === 1 ? inside(args[0]) : args.reduce((a, b) => join(a, b), undefined); return !v ? v : v.top || v.ids.some((y) => atoms[y].k !== "Int" && atoms[y].k !== "Float") ? join(INT, FLOAT) : v; }
            if (/^nativemath\.\w+$/.test(id)) return FLOAT;
            const t = DOM[id];
            if (!READS.has(id)) args.forEach(escape);
            if (t && /^List</.test(t)) return list(i, ofType(t.slice(5, -1)));
            return t ? ofType(t) : /\.(setAttribute|removeAttribute|appendChild|remove|append|replaceWith|before|after|preventDefault|stopPropagation|clearTimeout|clearInterval|focus|blur|setTextData)$/.test(id) ? NULL : TOP;
        };
        const step = (x, st, i) => {
            const flat = (v) => (v?.ref ? (escape(v.get()), TOP) : v), s = st.s, pop = (k = 1) => { for (let j = 0; j < k; j++) s.pop(); }, push = (v) => s.push(v), take = (k) => s.splice(s.length - k, k).map(flat), local = (k) => (cell.has(k) ? fact(at(k)) : st.l[k]);
            const store = (k, v) => { if (cell.has(k)) learn(at(k), v); else st.l[k] = v; };
            switch (x.o) {
                case "LoadConstant": push(ofConst(K[x.a])); break;
                case "LoadGlobal": push(fact(`g${x.a}`)); break;
                case "StoreGlobal": learn(`g${x.a}`, flat(s.pop())); break;
                case "LoadLocal": push(local(x.a)); break;
                case "StoreLocal": { const v = s.pop(); if (v?.ref && cell.has(x.a)) { escape(v.get()); learn(at(x.a), TOP); } else store(x.a, v); break; }
                case "LoadUpvalue": push(fact(origin(f, x.a))); break;
                case "StoreUpvalue": learn(origin(f, x.a), flat(s.pop())); break;
                case "CreateLocalReference": { const k = x.a; push({ ref: true, get: () => local(k), set: (v) => store(k, join(local(k), v)) }); break; }
                case "CreateGlobalReference": push({ ref: true, get: () => fact(`g${x.a}`), set: (v) => learn(`g${x.a}`, v) }); break;
                case "CreateUpvalueReference": { const o = origin(f, x.a); push({ ref: true, get: () => fact(o), set: (v) => learn(o, v) }); break; }
                case "CreateObjectFieldReference": { const o = s.pop(), places = fieldPlaces(o, x.a, x.b); push({ ref: true, get: () => places.reduce((a, p) => join(a, fact(p)), undefined), set: (v) => places.forEach((p) => learn(p, v)) }); break; }
                case "CreateNativePropertyReference": { const o = s.pop(), name = K[x.a]; push({ ref: true, get: () => member(i, o, name, [], true), set: (v) => { if (!o || o.top || o.ids.some((y) => atoms[y].k !== "O")) escape(v); M.classes.forEach((c, k) => { if (!o || o.top || o.ids.includes(atomId.get(`O:${k}`))) c[2].forEach((d, j) => { if (d[0] === name) learn(`c${k}.${j}`, o?.top ? TOP : v); }); }); } }); break; }
                case "CreateIndexReference": { const k = s.pop(), r = s.pop(); push({ ref: true, get: () => valueIn(r), set: (v) => storeIn(r, k, v) }); break; }
                case "LoadReference": { const r = s.pop(); push(r?.ref ? r.get() : TOP); break; }
                case "StoreReference": case "StoreReferenceDiscard": { const v = flat(s.pop()), r = s.pop(); if (r?.ref) r.set(v); else escape(v); if (x.o === "StoreReference") push(v); break; }
                case "CheckType": case "CastType": push(narrow(s.pop(), K[x.a])); break;
                case "TypeIs": case "Not": case "ToBoolean": case "IsEnumVariant": pop(); push(BOOL); break;
                case "CopyValue": break;
                case "Duplicate": push(s[s.length - 1]); break;
                case "Add": case "Subtract": case "Multiply": case "Divide": case "Remainder": {
                    const b = s.pop(), a = s.pop();
                    if (a === undefined || b === undefined) { push(undefined); break; }
                    if (a.top || b.top || [...a.ids, ...b.ids].some((y) => !["Int", "Float", "String", "S", "Null"].includes(atoms[y].k))) { push(TOP); break; }
                    let r; if (has(a, "Int") && has(b, "Int")) r = join(r, INT); if ((has(a, "Float") && (has(b, "Float") || has(b, "Int"))) || (has(b, "Float") && has(a, "Int"))) r = join(r, FLOAT); if (x.o === "Add" && has(a, "String") && has(b, "String")) r = join(r, STRING);
                    push(r); break;
                }
                case "Negate": { const a = s.pop(); push(a === undefined ? undefined : a.top ? TOP : only(a, (y) => y.k !== "Null" && y.k !== "String" && y.k !== "S")); break; }
                case "Equal": case "NotEqual": case "Less": case "LessOrEqual": case "Greater": case "GreaterOrEqual": pop(2); push(BOOL); break;
                case "JumpIfFalse": pop(); break;
                case "CallFlet": push(enter(x.a, take(x.b))); break;
                case "CallObjectMethod": case "CallNativeMethod": { const args = take(x.b), r = s.pop(); push(member(i, r, K[x.a], args, false)); break; }
                case "GetNativeProperty": push(member(i, s.pop(), K[x.a], [], true)); break;
                case "CallNative": push(ofNative(i, M.natives[x.a], take(x.b))); break;
                case "CreateObject": push(one("O", x.a)); break;
                case "CreateError": pop(x.a === 2 ? 2 : 1); push(ERROR); break;
                case "GetObjectField": push(fieldPlaces(s.pop(), x.a, x.b).reduce((a, p) => join(a, fact(p)), undefined)); break;
                case "SetObjectField": case "InitializeObjectField": { const v = flat(s.pop()), o = s.pop(); fieldPlaces(o, x.a, x.b).forEach((p) => learn(p, v)); push(v); break; }
                case "GetRecordField": pop(); push(fact(`d${x.b}.${x.a}`)); break;
                case "MakeRecord": take(x.b).forEach((v, j) => learn(`d${x.a}.${j}`, M.records[x.a][2].includes(j) ? narrow(v, "Float?") : v)); push(one("R", x.a)); break;
                case "UpdateRecordField": { const v = flat(s.pop()); learn(`d${x.b}.${x.a}`, v); break; }
                case "CopyRecord": break;
                case "MakeEnum": { const k = M.enums[x.a][2][x.b]; take(k).forEach((v, j) => learn(`n${x.a}.${x.b}.${j}`, v)); push(one("N", x.a)); break; }
                case "GetEnumPayload": { const e = s.pop(); if (e === undefined) { push(undefined); break; } if (e.top) { push(TOP); break; } let r; for (const y of e.ids) if (atoms[y].k === "N") M.enums[atoms[y].x][2].forEach((m, k) => { if (x.a < m) r = join(r, fact(`n${atoms[y].x}.${k}.${x.a}`)); }); push(r); break; }
                case "CreateList": { let v = make([]); for (const y of take(x.a)) v = join(v, y); push(list(i, v)); break; }
                case "CreateMap": { const v = take(2 * x.a), h = here(i); v.forEach((y, j) => learn(`${j % 2 ? "V" : "K"}${h}`, y)); push(one("M", h)); break; }
                case "GetIndex": { pop(); push(valueIn(s.pop())); break; }
                case "SetIndex": { const v = flat(s.pop()), k = flat(s.pop()), r = s.pop(); storeIn(r, k, v); push(v); break; }
                case "SliceList": { pop(3); const r = s.pop(); push(r === undefined ? undefined : r.top ? TOP : r.ids.length && r.ids.every((y) => atoms[y].k === "String" || atoms[y].k === "S") ? STRING : list(i, inside(r))); break; }
                case "GetIterationVersion": pop(); push(INT); break;
                case "GetIterationCount": pop(2); push(INT); break;
                case "GetIterationItem": { pop(2); push(inside(s.pop())); break; }
                case "GetIterationValue": { pop(2); push(valueIn(s.pop())); break; }
                case "Pop": pop(); break;
                case "MakeClosure": push(one("F", x.a)); break;
                case "CallValue": { const args = take(x.b); push(callClosure(s.pop(), args)); break; }
                case "CreateCollection": {
                    const h = `${COLLECTIONS[x.a - 17]}@${here(i)}`; let v = one("Q", h);
                    if (x.b === 1) { const from = flat(s.pop()); if (from) { learn(`A${h}`, inside(from)); if (MAPS.test(h)) learn(`B${h}`, valueIn(from)); if (from.top) v = join(v, one("Q*", COLLECTIONS[x.a - 17])); else for (const y of from.ids) if (/^Q/.test(atoms[y].k) && nameOf(atoms[y]) === COLLECTIONS[x.a - 17]) v = join(v, make([y])); } } // the same one, when it is of that kind already
                    push(v); break;
                }
                case "CreateFuture": push(one("W")); break;
                case "CompleteFuture": { escape(s.pop()); pop(); break; }
                case "CompletedFuture": escape(s.pop()); push(one("W")); break;
                case "FutureThen": { const g = s.pop(); pop(); if (g && !g.top) for (const y of g.ids) if (atoms[y].k === "F") for (let p = 0; p < P.funcs[atoms[y].x].params; p++) learn(`p${atoms[y].x}.${p}`, TOP); break; }
                case "AppendChildren": { const v = s.pop(), l = s.pop(); escape(v); storeIn(l, undefined, TOP); break; }
                case "Return": learn(`r${f.index}`, flat(s.pop())); break;
                case "Throw": if (x.a !== 1) learn("T", s.pop()); break;
                default: break;
            }
        };
        const fieldPlaces = (o, a, b) => { if (!o || o.top) return below(M.classes[b][0]).map((c) => `c${c}.${a}`); const own = o.ids.filter((y) => atoms[y].k === "O").map((y) => `c${atoms[y].x}.${a}`); return own; };
        // What a test says on each side of its jump: `x == null`, `x is T`, and the value kept on the stack by `??`.
        const target = new Set(c.flatMap((x) => (JUMPS.has(x.o) ? [x.a] : [])));
        const learnt = (i, st, holds) => {
            if (target.has(i) || target.has(i - 1)) return st;
            const q = c[i - 1]; let from, f2;
            if ((q?.o === "Equal" || q?.o === "NotEqual") && c[i - 2]?.o === "LoadConstant" && K[c[i - 2].a] === null && !target.has(i - 2)) { from = c[i - 3]; f2 = (v) => (!v || v.top || v.ref ? v : only(v, (a) => (a.k === "Null") === ((q.o === "Equal") === holds))); }
            else if (q?.o === "TypeIs" && holds) { from = c[i - 2]; f2 = (v) => (!v || v.ref ? v : narrow(v, K[q.a])); }
            if (!from) return st;
            const out = { l: st.l, s: st.s, t: st.t };
            if (from.o === "LoadLocal" && !cell.has(from.a)) { out.l = st.l.slice(); out.l[from.a] = f2(st.l[from.a]); }
            else if (from.o === "Duplicate" && st.s.length) { out.s = st.s.slice(); out.s[out.s.length - 1] = f2(out.s[out.s.length - 1]); }
            return out;
        };
        const work = [0]; meet(0, start);
        while (work.length) {
            const i = work.pop(); if (i >= n) continue;
            const st = { l: IN[i].l.slice(), s: IN[i].s.slice(), t: IN[i].t.slice() }, x = c[i];
            if (x.o === "EnterTry") { const t = K[x.b]; const caught = t === "Any" || t === "Any?" ? (escape(fact("T")), TOP) : ofType(typeof t === "string" ? t : "Error"); st.t.push([x.a, st.s.slice(), caught]); }
            step(x, st, i);
            if (x.o === "LeaveTry") st.t.pop();
            for (const [h, base, caught] of st.t) if (x.o === "EnterTry" || x.o === "StoreLocal" || x.o.startsWith("StoreRef")) if (meet(h, { l: st.l, s: [...base, caught], t: st.t.slice(0, st.t.findIndex((y) => y[0] === h)) })) work.push(h);
            if (ends.has(x.o)) continue;
            const test = x.o === "JumpIfFalse";
            if (JUMPS.has(x.o) && x.o !== "EnterTry" && meet(x.a, test ? learnt(i, st, false) : st)) work.push(x.a);
            if (x.o !== "Jump" && meet(i + 1, test ? learnt(i, st, true) : st)) work.push(i + 1);
        }
    };
    let turns = 0;
    while (queue.size) { const [f] = queue; queue.delete(f); run(f); if (++turns > 4e5) throw new Error("flow: no end"); }

    // ---- What tree.mjs and js.mjs read: the names of types.
    const plain = (v) => (v?.ref ? null : typeName(v));
    for (const f of all(P)) {
        f.IN = f.sets.map((st) => st && { l: st.l.map(plain), s: st.s.map(plain) });
        const r = f.code.flatMap((x, i) => (x.o === "Return" && f.sets[i] ? [f.sets[i].s[f.sets[i].s.length - 1]] : []));
        f.void = r.length > 0 && r.every((v) => v === NULL);
    }
    P.flow = { /** The texts a value may be, when they are all known. */ texts: (v) => (v && !v.top && !v.ref && v.ids.length && v.ids.every((i) => atoms[i].k === "S") ? v.ids.map((i) => atoms[i].x) : null),
        /** The type of what is inside every list a value may be. */ inside: (v) => { if (!v || v.top || v.ref) return null; let r; for (const i of v.ids) { const a = atoms[i]; if (a.k === "Null") continue; r = join(r, a.k === "L" ? facts.get(`L${a.x}`) : a.k === "Q" ? facts.get(`A${a.x}`) : TOP); } return typeName(r); }, turns, facts: facts.size, sets: sets.size, canFail, narrow, typeName, TOP, show: (v) => v.ids.map((i) => `${atoms[i].k}${atoms[i].x === undefined ? "" : ":" + atoms[i].x}`).slice(0, 8).join(" ") };
    P.param = (i, p) => facts.get(`p${i}.${p}`);
    return P;
}
