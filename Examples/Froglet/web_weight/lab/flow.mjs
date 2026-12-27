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
import { bare, COLLECTIONS, DOM, MEMBERS, nullable, optionalOf, setAbove, unknownTo } from "./types.mjs";

const all = (P) => [P.top, ...P.funcs];
const ends = new Set(["Return", "Throw", "Halt"]);

export function flow(P, { exported = [], templates = new Map() } = {}) {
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
    // A Bool is true, false or both. An Int is a constant, "p" (a number from 0 up that a page cannot bring to 2^53: a length, or
    // what starts small and goes by one), "s" (the same, below 0 too), or any Int: a number or a BigInt.
    const NULL = one("Null"), INT = one("Int"), COUNT = one("Int", "p"), SMALL = one("Int", "s"), STRING = one("String"), YES = one("Bool", true), NO = one("Bool", false), BOOL = make([YES.ids[0], NO.ids[0]].sort((x, y) => x - y)), FLOAT = one("Float"), ERROR = one("Error");
    const SMALLEST = 2 ** 31, isInt = (i) => atoms[i].k === "Int";
    const intsOf = (ids) => { // the Ints of a set, as few as say enough
        const own = ids.filter(isInt); if (own.length < 2) return ids;
        const x = own.map((i) => atoms[i].x), rest = ids.filter((i) => !isInt(i));
        if (x.every((n) => typeof n === "number") && x.length <= 8) return ids;
        const wide = x.some((n) => n === undefined || (typeof n === "number" && Math.abs(n) > SMALLEST)) ? INT : x.every((n) => n === "p" || n >= 0) ? COUNT : SMALL;
        return [...rest, wide.ids[0]];
    };
    /** How big the Ints of a set may be: 0 from 0 up and small, 1 small, 2 any. */
    const sizeOf = (v) => { if (!v || v.top) return 2; let r = 0; for (const i of v.ids) if (isInt(i)) { const n = atoms[i].x; r = Math.max(r, n === "p" ? 0 : n === "s" ? 1 : n === undefined || Math.abs(n) > SMALLEST ? 2 : n < 0 ? 1 : 0); } return r; };
    const sized = [COUNT, SMALL, INT];
    /** Whether a condition takes a value as true, when every value it may be says the same ($tb). */
    const truth = (v) => {
        if (!v || v.top || v.ref || !v.ids.length) return undefined;
        let yes = false, no = false;
        for (const i of v.ids) { const { k, x } = atoms[i]; if (k === "Null") no = true; else if (k === "Bool") { if (x) yes = true; else no = true; } else if (k === "Int" && typeof x === "number") { if (x) yes = true; else no = true; } else if (k === "S") { if (x) yes = true; else no = true; } else if (["F", "F*", "O", "R", "N", "H", "W", "Error"].includes(k)) yes = true; else return undefined; }
        return yes === no ? undefined : yes;
    };
    const flag = (b) => (b === undefined ? BOOL : b ? YES : NO);
    /** The one constant a set holds: {v}, or null. */
    const constant = (v) => { if (!v || v.top || v.ref || v.ids.length !== 1) return null; const { k, x } = atoms[v.ids[0]]; return k === "Null" ? { v: null } : k === "Bool" || k === "S" || (k === "Int" && typeof x === "number") ? { v: x } : null; };
    /** Whether two values are equal, when it can be told. */
    const equal = (a, b) => {
        if (!a || !b || a.top || b.top || a.ref || b.ref || !a.ids.length || !b.ids.length) return undefined;
        const p = constant(a), q = constant(b);
        if (p && q) return p.v === q.v;
        const nulls = (v) => v.ids.every((i) => atoms[i].k === "Null"), none = (v) => !v.ids.some((i) => atoms[i].k === "Null");
        if ((nulls(a) && none(b)) || (nulls(b) && none(a))) return false;
        return undefined;
    };
    const least = new Map(); // a list's place -> how many it holds when it is made, at least
    const used = new Set(); // the functions whose result something may read
    const join = (a, b) => {
        if (a === b || b === undefined) return a; if (a === undefined) return b;
        if (a.top || b.top) return TOP;
        const k = a.n < b.n ? `${a.n}_${b.n}` : `${b.n}_${a.n}`; let r = pairs.get(k);
        if (!r) {
            let ids = [...new Set([...a.ids, ...b.ids])];
            // Some texts are known by their letters ("S"): a few of them, or any text.
            const texts = ids.filter((i) => atoms[i].k === "S"); if (texts.length > 24 || (texts.length && ids.some((i) => atoms[i].k === "String"))) ids = [...ids.filter((i) => atoms[i].k !== "S" && atoms[i].k !== "String"), atomId.get("String")];
            ids = intsOf(ids);
            pairs.set(k, (r = make(ids.sort((x, y) => x - y))));
        }
        return r;
    };
    const has = (v, kind) => !v || v.top || v.ids.some((i) => atoms[i].k === kind || (kind === "String" && atoms[i].k === "S"));
    const only = (v, f) => (v && !v.top ? make(v.ids.filter((i) => f(atoms[i]))) : v);

    P.known = (v) => !!v && !v.top && !v.ref && v.ids.length > 0 && v.ids.every((i) => atoms[i].k === "S"); // texts whose letters are known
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
            else if (a.k === "F") { const g = P.funcs[a.x]; used.add(a.x); for (let p = 0; p < g.params; p++) learn(`p${a.x}.${p}`, TOP); lose(`r${a.x}`); }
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
        else if (optionalOf(t)) { const x = ofType(optionalOf(t)); v = x.top ? TOP : join(x, NULL); }
        else if (t === "Bool") v = BOOL; else if (t === "Int" || t === "String" || t === "Float") v = one(t);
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
    // An element that holds no script, frame or the like, and is none: "Element!" (made by createElement, or from a template the
    // compiler wrote); "Element!^": the first element of such a template. A Text is only ever made by createTextNode.
    const bareHost = (x) => x.replace(/!.*$/, "");
    const nameOf = (a) => { switch (a.k) { case "L": case "L*": return "List"; case "M": case "M*": return "Map"; case "Q": return a.x.split("@")[0]; case "Q*": return a.x; case "F*": return "Function"; case "F": return `fun(${Array(P.funcs[a.x].params).fill("Any").join(", ")})`; case "W": return "Future"; case "O": return M.classes[a.x][0]; case "R": return `${M.records[a.x][3]}\x1e`; case "N": return M.enums[a.x][0]; case "H": return bareHost(a.x); case "S": return "String"; default: return a.k; } };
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
            else if (some.every((a) => a.k === "H" && ["Element", "Text", "Node", "DocumentFragment", "Document"].includes(bareHost(a.x)))) t = "Node";
        }
        names.set(v, t && (q && t.startsWith("fun(") ? `(${t})?` : t + q));
        return names.get(v);
    };
    // The two types of a Result<T, E>.
    const two = (t) => { let d = 0; for (let i = 7; i < t.length; i++) { const c = t[i]; if (c === "<" || c === "(") d++; else if (c === ">" || c === ")") d--; else if (c === "," && d === 0) return [t.slice(7, i), t.slice(i + 1, -1).trim()]; } return ["Any?", "Any?"]; };
    const isResult = (a, b) => a.k === "N" && M.enums[a.x][0] === "Result" && /^Result(<|$)/.test(b);
    /** Whether a value passes the test of a type, as the machine's `$is` tells it, in the same order: 2 as it is, 1 where it depends on
     *  the value or where the check gives another one (an Int that becomes a Float), 0 never. */
    const known = unknownTo(M), kind = (t, name) => t === name || t.startsWith(name + "<");
    const passing = (a, t) => {
        const nothing = a.k === "Null", yes = (is, some = false) => (is ? 2 : some ? 1 : 0);
        if (t.startsWith("fun(") || (t[0] === "(" && !t.endsWith("?")) || (t === "Function" && !known.names.has(t))) return yes(a.k === "F" || a.k === "F*");
        if (t.endsWith("?")) return nothing ? 2 : passing(a, t.slice(0, -1));
        if (optionalOf(t)) return nothing ? 2 : passing(a, optionalOf(t));
        if (t === "Any") return nothing ? 1 : 2; // null passes a check of Any, and is none of `is Any`
        if (t === "Null" || t === "Void") return yes(nothing);
        if (a.k === "R") return yes(t.startsWith(M.records[a.x][3] + "\x1e"));
        if (a.k === "O") return yes(M.classes[a.x][0] === t || M.classes[a.x][1].includes(t));
        if (a.k === "Q" || a.k === "Q*") return yes(kind(t, nameOf(a)));
        if (a.k === "W") return yes(kind(t, "Future"));
        if (a.k === "Y") return yes(false, t === "Length" || t === "LengthUnit");
        if (a.k === "N") return yes(!isResult(a, t) && M.enums[a.x][0] === t, isResult(a, t));
        if (a.k === "H") { const x = bareHost(a.x); return yes(x === t || (t === "Node" && ["Element", "Text", "Document", "DocumentFragment"].includes(x) && !CLASS.has("Node")) || (!HOST.has(t) && known(t)), HOST.has(x) && HOST.has(t) && (x === "Json") === (t === "Json")); }
        if (known(t)) return 2;
        if (a.k === "Int") return yes(t === "Int" || t === "Int64", /^(U?Int|Float)/.test(t) || t === "Byte" || t === "Number");
        if (a.k === "Float") return yes(["Float", "Float64", "Number", "Duration", "Angle"].includes(t), t === "Float32");
        if (a.k === "String" || a.k === "S") return yes(t === "String", t === "Style" || t === "__ui.Style");
        if (a.k === "Bool" || a.k === "Error") return yes(a.k === t);
        if (a.k === "L" || a.k === "L*") return yes(kind(t, "List") || kind(t, "ReadList"));
        if (a.k === "M" || a.k === "M*") return yes(kind(t, "Map") || kind(t, "ReadMap"));
        return nothing ? 0 : 1;
    };
    /** What of `v` passes the test of `t`, the values as they are. */
    const those = (v, t) => {
        if (v === undefined || t === "Any?") return v;
        if (v.top) return /^Float|^Number$/.test(t) ? join(ofType(t), INT) : ofType(t);
        const b = optionalOf(bare(t)) || bare(t), out = make(v.ids.filter((i) => passing(atoms[i], t) > 0));
        return v.ids.some((i) => atoms[i].k === "H" && atoms[i].x === "Node") && HOST.has(b) && b !== "Node" ? join(only(out, (a) => a.k !== "H"), one("H", b)) : out;
    };
    /** What of `v` passes the check of `t`: an Int becomes a Float there. */
    const narrow = (v, t) => {
        if (v === undefined || t === "Any?") return v;
        if (v.top) return ofType(t);
        const out = those(v, t);
        return /^Float/.test(t) && has(v, "Int") ? join(only(out, (a) => a.k !== "Int"), FLOAT) : out;
    };
    const canFail = (v, t) => v && (v.top ? t !== "Any?" : v.ids.some((i) => { const a = atoms[i]; return isResult(a, bare(t)) ? two(bare(t)).some((u, k) => canFail(facts.get(`n${a.x}.${k}.0`), u)) : passing(a, t) < 2; }));

    // ---- Where captured variables live, and what fields start with.
    const origin = (f, up) => { for (let g = f, u = up; g?.parent; ) { const [kind, slot] = g.caps[u]; if (kind === 0) return `${g.parent.index}:${slot}`; if (kind !== 1) return `g${slot}`; g = g.parent; u = slot; } return null; };
    const ofConst = (v) => (v === null ? NULL : typeof v === "string" ? one("S", v) : typeof v === "boolean" ? (v ? YES : NO) : typeof v === "number" ? one("Int", v) : v.I !== undefined ? INT : v.F !== undefined ? FLOAT : one("Y"));
    M.classes.forEach((c, x) => c[2].forEach((d, i) => { const s = `c${x}.${i}`; if (d[2] === 1) { learn(s, one("L", s)); learn(`L${s}`, make([])); } else if (d[2] === 2) { learn(s, one("M", s)); } else learn(s, d[2] ? one("Q", `${COLLECTIONS[d[2] - 3]}@${s}`) : ofConst(d[1])); }));
    const methods = new Map(); // name -> [class, function]
    M.classes.forEach((c, x) => { for (const [n, i] of Object.entries(c[3])) (methods.get(n) ?? methods.set(n, []).get(n)).push([x, i]); });
    // What the runtime itself may call: how an object shows, what it is equal to, its key.
    for (const n of ["toString", "equals", "hashCode"]) for (const [x, i] of methods.get(n) ?? []) { used.add(i); learn(`p${i}.0`, one("O", x)); for (let p = 1; p < P.funcs[i].params; p++) learn(`p${i}.${p}`, TOP); }
    for (const n of exported) { const i = P.funcs.findIndex((f) => f.name === n); if (i >= 0) { used.add(i); for (let p = 0; p < P.funcs[i].params; p++) learn(`p${i}.${p}`, TOP); lose(`r${i}`); } }
    if (M.app >= 0) used.add(M.app);
    for (const i of M.errors ?? []) learn(`p${i}.0`, ofType("Error"));

    // A variable of the module is null until the top code gets to its declaration: where something may read it before, it may be null.
    P.early = new Set();
    {
        const c = P.top.code, seen = new Set(), reads = new Set(), stored = new Set();
        const look = (f) => { for (const x of f.code) { if (x.o === "LoadGlobal" || x.o === "CreateGlobalReference") reads.add(x.a); if (x.o === "MakeClosure") for (const [k, s] of P.funcs[x.a].caps) if (k === 2) reads.add(s); if (x.o === "CallFlet" || x.o === "MakeClosure") enter1(x.a); if (["CallObjectMethod", "CallNativeMethod", "GetNativeProperty"].includes(x.o)) for (const [, i] of methods.get(K[x.a]) ?? []) enter1(i); } };
        const enter1 = (i) => { if (seen.has(i)) return; seen.add(i); look(P.funcs[i]); };
        c.forEach((x) => { if (x.o === "StoreGlobal" && !stored.has(x.a)) { if (reads.has(x.a)) { P.early.add(x.a); learn(`g${x.a}`, NULL); } stored.add(x.a); } else look({ code: [x] }); });
        // One that no straight way of the top code stores for sure is not looked into: a jump over its declaration.
        const over = c.flatMap((x, i) => (JUMPS.has(x.o) && x.a > i ? [[i, x.a]] : [])); c.forEach((x, i) => { if (x.o === "StoreGlobal" && !P.early.has(x.a) && c.findIndex((y) => y.o === "StoreGlobal" && y.a === x.a) === i && over.some(([p, q]) => p < i && i < q)) { P.early.add(x.a); learn(`g${x.a}`, NULL); } });
        for (const g of reads) if (!stored.has(g)) { P.early.add(g); learn(`g${g}`, NULL); }
    }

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
        const enter = (i, args, dropped = false) => { const g = P.funcs[i]; if (!dropped) used.add(i); if (g.params !== args.length) return undefined; args.forEach((a, p) => learn(`p${i}.${p}`, a)); const r = fact(`r${i}`); return g.rt >= 0 && r ? narrow(r, types[g.rt]) : r; };
        const callClosure = (g, args, dropped = false) => { if (!g) return undefined; if (g.top || has(g, "F*")) { args.forEach(escape); return TOP; } let r; for (const x of g.ids) if (atoms[x].k === "F") r = join(r, enter(atoms[x].x, args, dropped)); return r; };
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
                if (a.k === "S" && ["startsWith", "endsWith", "contains"].includes(name) && P.known(args[0])) { const all = args[0].ids.map((y) => a.x[name === "contains" ? "includes" : name](atoms[y].x)); g = flag(all.every((b) => b === all[0]) ? all[0] : undefined); }
                else if (a.k === "String" || a.k === "S") g = name === "split" || name === "chars" ? list(i, STRING) : name === "length" ? COUNT : name === "indexOf" || name === "lastIndexOf" ? SMALL : MEMBERS[name] ? ofType(MEMBERS[name]) : ["charAt", "padStart", "padEnd", "trimStart", "trimEnd", "toString", "value"].includes(name) ? STRING : lost();
                else if (a.k === "Int" || a.k === "Float") g = name === "toFixed" || name === "toString" ? STRING : name === "abs" ? one(a.k) : name === "isNaN" ? BOOL : lost();
                else if (a.k === "Error") g = prop && (name === "code" || name === "message") ? STRING : lost();
                else if (a.k === "L") {
                    const e = fact(`L${a.x}`), never = !e || (!e.top && !e.ids.length); // a list in which nothing is ever put
                    if (never && ["length", "isEmpty", "contains"].includes(name)) { out = join(out, name === "length" ? one("Int", 0) : flag(name === "isEmpty")); continue; }
                    switch (name) {
                        case "length": case "indexOf": case "count": g = name === "indexOf" ? SMALL : COUNT; if (name === "count" && args[0]) callClosure(args[0], [e]); break;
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
                        case "length": g = COUNT; break; case "isEmpty": case "containsKey": case "remove": g = k === undefined ? flag(name === "isEmpty") : BOOL; break;
                        case "get": g = join(v, args[1] ?? NULL); break; case "set": learn(`K${a.x}`, args[0]); learn(`V${a.x}`, args[1]); g = NULL; break; case "clear": g = NULL; break;
                        case "keys": g = list(i, k); break; case "values": g = list(i, v); break;
                        default: escape(make([x])); g = lost();
                    }
                } else if (a.k === "Q" || a.k === "Q*") {
                    const k = nameOf(a), known = a.k === "Q", me = make([x]), In = known ? fact(`A${a.x}`) : TOP, Va = known ? fact(`B${a.x}`) : TOP, put = (v, p = "A") => (known ? learn(p + a.x, v) : escape(v)), map = MAPS.test(k);
                    if (name === "length") g = COUNT; else if (name === "isEmpty") g = BOOL; else if (name === "clear") g = NULL;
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
                else if (a.k === "H") g = ofNative(i, `${a.x === "Json" ? "std.json" : "std.dom"}.$${bareHost(a.x)}.${name}`, [make([x]), ...args]);
                else { if (a.k === "W" && name === "then" && args[0]) callClosure(args[0], [TOP]); g = lost(); }
                out = join(out, g);
            }
            if (out?.top) args.forEach(escape);
            return out;
        };
        const READS = new Set(["std.str", "std.print", "std.len", "std.typeOf", "std.Int", "std.Float", "std.Bool"]);
        // Elements of a template the compiler wrote, or that createElement made: what they are, and what is found in them.
        const host = (v, test) => !!v && !v.top && !v.ref && v.ids.length > 0 && v.ids.every((y) => atoms[y].k === "H" && test(atoms[y].x));
        const each = (v, f) => v.ids.reduce((r, y) => join(r, f(atoms[y].x)), undefined);
        const ofElement = (i, id, args) => {
            const what = id.replace(/^std\.dom\.\$\w+\./, ""), on = args[0], made = one("H", "Element!");
            if (id === "std.dom.$Document.createElement") return made;
            if (id === "std.dom.$Document.getElementById" && P.known(args[1]) && args[1].ids.every((y) => templates.has(atoms[y].x))) return join(args[1].ids.reduce((r, y) => join(r, one("H", `Element!t${atoms[y].x}`)), undefined), NULL);
            if (!host(on, (x) => x.includes("!"))) return undefined;
            if (what === "content" && host(on, (x) => x.startsWith("Element!t"))) return each(on, (x) => one("H", `DocumentFragment!${x.slice(9)}`));
            if (what === "cloneNode") return on;
            if (what === "querySelectorAll" || what === "children") {
                const s = here(i);
                if (P.known(args[1]) && args[1].ids.every((y) => atoms[y].x === "[data-fx]") && host(on, (x) => templates.has(x.slice(17)))) least.set(s, Math.min(...on.ids.map((y) => templates.get(atoms[y].x.slice(17)).holes)) + (f.name === "fx_open" && c.filter((x) => /Method$/.test(x.o) && K[x.a] === "add").length === 1 ? 1 : 0));
                else least.set(s, 0);
                return list(i, made);
            }
            if (what === "firstElementChild" && host(on, (x) => templates.get(x.slice(17))?.root)) return each(on, (x) => one("H", `Element!^${x.slice(17)}`));
            if (what === "hasAttribute" && P.known(args[1]) && args[1].ids.every((y) => atoms[y].x === "data-fx-svg") && host(on, (x) => x.startsWith("Element!^"))) { const svg = on.ids.map((y) => templates.get(atoms[y].x.slice(9)).svg); return svg.every((b) => b === svg[0]) ? flag(svg[0]) : BOOL; }
            if (["querySelector", "firstElementChild", "lastElementChild"].includes(what)) return join(made, NULL);
            return undefined;
        };
        const ofNative = (i, id, args) => {
            if (/\.(addEventListener|removeEventListener)$/.test(id)) { callClosure(args[2], [one("H", "Event")], true); return NULL; }
            if (/\.(setTimeout|setInterval)$/.test(id)) { callClosure(args[0], [], true); return INT; }
            if (id === "std.dom.requestAnimationFrame") { callClosure(args[0], [FLOAT], true); return INT; }
            if (id === "std.min" || id === "std.max" || id === "std.clamp") { const v = args.length === 1 ? inside(args[0]) : args.reduce((a, b) => join(a, b), undefined); return !v ? v : v.top || v.ids.some((y) => atoms[y].k !== "Int" && atoms[y].k !== "Float") ? join(INT, FLOAT) : v; }
            if (/^nativemath\.\w+$/.test(id)) return FLOAT;
            const known = id.startsWith("std.dom.") ? ofElement(i, id, args) : undefined; if (known !== undefined) return known;
            const t = DOM[id];
            if (!READS.has(id)) args.forEach(escape);
            if (t && /^List</.test(t)) return list(i, ofType(t.slice(5, -1)));
            return t ? ofType(t) : /\.(setAttribute|removeAttribute|appendChild|remove|append|replaceWith|before|after|preventDefault|stopPropagation|clearTimeout|clearInterval|focus|blur|setTextData)$/.test(id) ? NULL : TOP;
        };
        // One more, or one less, of what is small stays small: 2^53 steps of a thousand millionth of a second are 104 days.
        const step1 = (o, a, b) => { const n = sizeOf(a), m = sizeOf(b), by = constant(b)?.v; if (n > 1 || m > 1) return INT; if (Math.abs(by) === 1 || by === 0) return n === 0 && (by === 0 || (by === 1) === (o === "Add")) ? COUNT : SMALL; const of = constant(a)?.v; return o === "Add" && Math.abs(of) <= 1 ? (m === 0 && of >= 0 ? COUNT : SMALL) : INT; };
        const step = (x, st, i) => {
            const flat = (v) => { if (!v?.ref) return v; escape(ofRef(v)); toRef(v, TOP); return TOP; }, s = st.s, pop = (k = 1) => { for (let j = 0; j < k; j++) s.pop(); }, push = (v) => s.push(v), take = (k) => s.splice(s.length - k, k).map(flat), local = (k) => (cell.has(k) ? fact(at(k)) : st.l[k]);
            const store = (k, v) => { if (cell.has(k)) learn(at(k), v); else st.l[k] = v; };
            const ofRef = (r) => (r.slot === undefined ? r.get() : local(r.slot)), toRef = (r, v) => { if (r.slot === undefined) r.set(v); else { store(r.slot, cell.has(r.slot) ? v : join(st.l[r.slot], v)); st.given = true; } };
            switch (x.o) {
                case "LoadConstant": push(ofConst(K[x.a])); break;
                case "LoadGlobal": push(fact(`g${x.a}`)); break;
                case "StoreGlobal": learn(`g${x.a}`, flat(s.pop())); break;
                case "LoadLocal": push(local(x.a)); break;
                case "StoreLocal": { const v = s.pop(); if (v?.ref && cell.has(x.a)) { flat(v); learn(at(x.a), TOP); } else store(x.a, v); break; }
                case "LoadUpvalue": push(fact(origin(f, x.a))); break;
                case "StoreUpvalue": learn(origin(f, x.a), flat(s.pop())); break;
                case "CreateLocalReference": push({ ref: true, slot: x.a }); break;
                case "CreateGlobalReference": push({ ref: true, get: () => fact(`g${x.a}`), set: (v) => learn(`g${x.a}`, v) }); break;
                case "CreateUpvalueReference": { const o = origin(f, x.a); push({ ref: true, get: () => fact(o), set: (v) => learn(o, v) }); break; }
                case "CreateObjectFieldReference": { const o = s.pop(), places = fieldPlaces(o, x.a, x.b); push({ ref: true, get: () => places.reduce((a, p) => join(a, fact(p)), undefined), set: (v) => places.forEach((p) => learn(p, fieldType(v, x.a, x.b))) }); break; }
                case "CreateNativePropertyReference": { const o = s.pop(), name = K[x.a]; push({ ref: true, get: () => member(i, o, name, [], true), set: (v) => { if (!o || o.top || o.ids.some((y) => atoms[y].k !== "O")) escape(v); M.classes.forEach((c, k) => { if (!o || o.top || o.ids.includes(atomId.get(`O:${k}`))) c[2].forEach((d, j) => { if (d[0] === name) learn(`c${k}.${j}`, o?.top ? TOP : v); }); }); } }); break; }
                case "CreateIndexReference": { const k = s.pop(), r = s.pop(); push({ ref: true, on: r, get: () => valueIn(r), set: (v) => storeIn(r, k, v) }); break; }
                case "LoadReference": { const r = s.pop(); push(r?.ref ? ofRef(r) : TOP); break; }
                case "StoreReference": case "StoreReferenceDiscard": { const v = flat(s.pop()), r = s.pop(); if (r?.ref) toRef(r, v); else escape(v); if (x.o === "StoreReference") push(v); break; }
                case "CheckType": push(narrow(s.pop(), K[x.a])); break;
                case "CastType": push(those(s.pop(), K[x.a])); break;
                case "TypeIs": case "IsEnumVariant": pop(); push(BOOL); break;
                case "Not": { const t = truth(s.pop()); push(flag(t === undefined ? t : !t)); break; }
                case "ToBoolean": push(flag(truth(s.pop()))); break;
                case "CopyValue": break;
                case "Duplicate": push(s[s.length - 1]); break;
                case "Add": case "Subtract": case "Multiply": case "Divide": case "Remainder": {
                    const b = s.pop(), a = s.pop();
                    if (a === undefined || b === undefined) { push(undefined); break; }
                    if (a.top || b.top || [...a.ids, ...b.ids].some((y) => !["Int", "Float", "String", "S", "Null"].includes(atoms[y].k))) { push(TOP); break; }
                    let r; if (has(a, "Int") && has(b, "Int")) r = join(r, x.o === "Add" || x.o === "Subtract" ? step1(x.o, a, b) : x.o === "Remainder" && sizeOf(a) < 2 && sizeOf(b) < 2 ? sized[sizeOf(a)] : x.o === "Divide" && sizeOf(a) < 2 && sizeOf(b) < 2 ? sized[Math.max(sizeOf(a), sizeOf(b))] : INT); if ((has(a, "Float") && (has(b, "Float") || has(b, "Int"))) || (has(b, "Float") && has(a, "Int"))) r = join(r, FLOAT); if (x.o === "Add" && has(a, "String") && has(b, "String")) r = join(r, STRING);
                    push(r); break;
                }
                case "Negate": { const a = s.pop(); push(a === undefined ? undefined : a.top ? TOP : join(only(a, (y) => y.k !== "Null" && y.k !== "String" && y.k !== "S" && y.k !== "Int"), has(a, "Int") ? (sizeOf(a) < 2 ? SMALL : INT) : undefined)); break; }
                case "Equal": case "NotEqual": { const b = s.pop(), t = equal(s.pop(), b); push(flag(t === undefined ? t : t === (x.o === "Equal"))); break; }
                case "Less": { const b = constant(s.pop()), a = constant(s.pop()); push(flag(a && b && typeof a.v === "number" && typeof b.v === "number" ? a.v < b.v : undefined)); break; }
                case "LessOrEqual": case "Greater": case "GreaterOrEqual": pop(2); push(BOOL); break;
                case "JumpIfFalse": pop(); break;
                case "CallFlet": push(enter(x.a, take(x.b), c[i + 1]?.o === "Pop")); break;
                case "CallObjectMethod": case "CallNativeMethod": { const args = take(x.b), r = s.pop(); push(member(i, r, K[x.a], args, false)); break; }
                case "GetNativeProperty": push(member(i, s.pop(), K[x.a], [], true)); break;
                case "CallNative": push(ofNative(i, M.natives[x.a], take(x.b))); break;
                case "CreateObject": push(one("O", x.a)); break;
                case "CreateError": pop(x.a === 2 ? 2 : 1); push(ERROR); break;
                case "GetObjectField": push(fieldPlaces(s.pop(), x.a, x.b).reduce((a, p) => join(a, fact(p)), undefined)); break;
                case "SetObjectField": case "InitializeObjectField": { const v = flat(s.pop()), o = s.pop(); const w = fieldType(v, x.a, x.b); fieldPlaces(o, x.a, x.b).forEach((p) => learn(p, w)); push(w); break; }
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
                case "GetIterationVersion": pop(); push(COUNT); break;
                case "GetIterationCount": { pop(); const r = s.pop(); push(r && !r.top && !r.ref && r.ids.length && r.ids.every((y) => { const a = atoms[y], e = a.k === "L" ? fact(`L${a.x}`) : a.k === "M" ? fact(`K${a.x}`) : TOP; return !e || (!e.top && !e.ids.length); }) ? one("Int", 0) : COUNT); break; }
                case "GetIterationItem": { pop(2); push(inside(s.pop())); break; }
                case "GetIterationValue": { pop(2); push(valueIn(s.pop())); break; }
                case "Pop": pop(); break;
                case "MakeClosure": push(one("F", x.a)); break;
                case "CallValue": { const args = take(x.b); push(callClosure(s.pop(), args, c[i + 1]?.o === "Pop")); break; }
                case "CreateCollection": {
                    const h = `${COLLECTIONS[x.a - 17]}@${here(i)}`; let v = one("Q", h);
                    if (x.b === 1) { const from = flat(s.pop()); if (from) { learn(`A${h}`, inside(from)); if (MAPS.test(h)) learn(`B${h}`, valueIn(from)); if (from.top) v = join(v, one("Q*", COLLECTIONS[x.a - 17])); else for (const y of from.ids) if (/^Q/.test(atoms[y].k) && nameOf(atoms[y]) === COLLECTIONS[x.a - 17]) v = join(v, make([y])); } } // the same one, when it is of that kind already
                    push(v); break;
                }
                case "CreateFuture": push(one("W")); break;
                case "CompleteFuture": { escape(s.pop()); pop(); break; }
                case "CompletedFuture": escape(s.pop()); if (x.a > 1) pop(); push(one("W")); break;
                case "FutureThen": { const g = s.pop(); pop(x.a ? 2 : 1); if (g && !g.top) for (const y of g.ids) if (atoms[y].k === "F") for (let p = 0; p < P.funcs[atoms[y].x].params; p++) learn(`p${atoms[y].x}.${p}`, TOP); break; }
                case "AppendChildren": { const v = s.pop(), l = s.pop(); escape(v); storeIn(l, undefined, TOP); break; }
                case "Return": learn(`r${f.index}`, flat(s.pop())); break;
                case "Throw": if (x.a !== 1) learn("T", s.pop()); break;
                default: break;
            }
        };
        const fieldType = (v, a, b) => { const d = M.classes[b][2][a]; return d?.[3] === undefined ? v : narrow(v, types[d[3]]); }; // a store that is checked
        const fieldPlaces = (o, a, b) => { if (!o || o.top) return below(M.classes[b][0]).map((c) => `c${c}.${a}`); const own = o.ids.filter((y) => atoms[y].k === "O").map((y) => `c${atoms[y].x}.${a}`); return own; };
        // What a test says on each side of its jump: `x == null`, `x is T`, and the value kept on the stack by `??`.
        const target = new Set(c.flatMap((x) => (JUMPS.has(x.o) ? [x.a] : [])));
        const learnt = (i, st, holds) => {
            if (target.has(i) || target.has(i - 1)) return st;
            const q = c[i - 1]; let from, f2;
            if ((q?.o === "Equal" || q?.o === "NotEqual") && c[i - 2]?.o === "LoadConstant" && K[c[i - 2].a] === null && !target.has(i - 2)) { from = c[i - 3]; f2 = (v) => (!v || v.top || v.ref ? v : only(v, (a) => (a.k === "Null") === ((q.o === "Equal") === holds))); }
            else if (q?.o === "TypeIs" && holds) { from = c[i - 2]; f2 = (v) => (!v || v.ref ? v : those(v, K[q.a])); }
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
            for (const [h, base, caught] of st.t) if (x.o === "EnterTry" || x.o === "StoreLocal" || st.given) if (meet(h, { l: st.l, s: [...base, caught], t: st.t.slice(0, st.t.findIndex((y) => y[0] === h)) })) work.push(h);
            if (ends.has(x.o)) continue;
            const test = x.o === "JumpIfFalse", known = test ? truth(IN[i].s[IN[i].s.length - 1]) : undefined;
            if (JUMPS.has(x.o) && x.o !== "EnterTry" && known !== true && meet(x.a, test ? learnt(i, st, false) : st)) work.push(x.a);
            if (x.o !== "Jump" && known !== false && meet(i + 1, test ? learnt(i, st, true) : st)) work.push(i + 1);
        }
    };
    let turns = 0;
    while (queue.size) { const [f] = queue; queue.delete(f); run(f); if (++turns > 4e5) throw new Error("flow: no end"); }

    // ---- What tree.mjs and js.mjs read: the names of types.
    const plain = (v) => (v?.ref ? null : typeName(v));
    for (const f of all(P)) {
        f.IN = f.sets.map((st) => st && { l: st.l.map(plain), s: st.s.map(plain) });
        const r = f.code.flatMap((x, i) => (x.o === "Return" && f.sets[i] ? [f.sets[i].s[f.sets[i].s.length - 1]] : []));
        const same = r.length > 0 && r.every((v) => v === r[0]) ? constant(r[0]) : null;
        f.void = same !== null && same.v === null; f.always = same; f.unused = !used.has(f.index);
        f.code.forEach((x, i) => { if (x.o === "JumpIfFalse" && f.sets[i]) x.known = truth(f.sets[i].s[f.sets[i].s.length - 1]); });
    }
    P.flow = { gone, givenAway: () => [...gone].filter((i) => atoms[i].k === "F").map((i) => atoms[i].x), origin, least: (site) => least.get(site) ?? 0,
        /** Whether a place other than `but` may hold one of these values. */ held: (v, but) => [...facts].some(([p, w]) => p !== but && (w.top ? v.ids.some((i) => gone.has(i)) : w.ids.some((i) => v.ids.includes(i)))),
        /** Whether these are elements that hold no script or the like and are none, or texts. */ own: (v) => !!v && !v.top && !v.ref && v.ids.length > 0 && v.ids.every((i) => atoms[i].k === "H" && (atoms[i].x.includes("!") || atoms[i].x === "Text")),
        /** Whether nothing is ever put in the collections a value may be. */ empty: (v) => !!v && !v.top && !v.ref && v.ids.length > 0 && v.ids.every((i) => { const a = atoms[i], e = a.k === "L" ? facts.get(`L${a.x}`) : a.k === "M" ? facts.get(`K${a.x}`) : TOP; return !gone.has(i) && (!e || (!e.top && !e.ids.length)); }),
        truth, constant, sizeOf, atomsOf: (v) => (v && !v.top && !v.ref ? v.ids.map((i) => atoms[i]) : null), facts: (p) => facts.get(p),
        /** The texts a value may be, when they are all known. */ texts: (v) => (v && !v.top && !v.ref && v.ids.length && v.ids.every((i) => atoms[i].k === "S") ? v.ids.map((i) => atoms[i].x) : null),
        /** The type of what is inside every list a value may be. */ inside: (v) => { if (!v || v.top || v.ref) return null; let r; for (const i of v.ids) { const a = atoms[i]; if (a.k === "Null") continue; r = join(r, a.k === "L" ? facts.get(`L${a.x}`) : a.k === "Q" ? facts.get(`A${a.x}`) : TOP); } return typeName(r); }, turns, canFail, narrow, typeName, TOP, show: (v) => v.ids.map((i) => `${atoms[i].k}${atoms[i].x === undefined ? "" : ":" + atoms[i].x}`).slice(0, 8).join(" ") };
    P.param = (i, p) => facts.get(`p${i}.${p}`);
    return P;
}
