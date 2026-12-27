// types.mjs: what the instructions of a built module say of the types of their operands (a prototype's stand-in for what the
// compiler knows). infer(P) gives every function `IN`: for each instruction that something reaches, the types of the
// operands on the stack in front of it (null: not known), and `lin`: those of the locals.
//
// The whole program is followed at once: a global, a field, a captured variable or an untyped result has the type that
// everything stored there has. What a type says of the inside of a value is not proven: a List<Int> is only checked to be a
// list, a fun(): Int to be a function, and another name for the same list can put a String in it, which the machine tells
// where the element is used. `trust` takes the types at their word, to know what a language that kept them would gain.
import { JUMPS } from "./ir.mjs";

const NUMBER = new Set(["Int", "Float"]);
export const join = (a, b) => {
    if (a === undefined) return b;
    if (b === undefined || a === b) return a;
    if (a === null || b === null) return null;
    if (a === "Null") return b.endsWith("?") ? b : b + "?";
    if (b === "Null") return a.endsWith("?") ? a : a + "?";
    if (a + "?" === b) return b;
    if (b + "?" === a) return a;
    if (typeof a !== "string" || typeof b !== "string") return null;
    const kind = /^(List|Map)(<|\?|$)/.exec(a)?.[1]; // two kinds of List are a List
    return kind && new RegExp(`^${kind}(<|\\?|$)`).test(b) ? kind + (a.endsWith("?") || b.endsWith("?") ? "?" : "") : null;
};
/** Whether a value known as `have` passes the check of `want`, unchanged: what `$is` answers for every such value. A list passes
 *  any List<...>, a map any Map<...>, a function any fun(...): the machine looks no further. */
export const COLLECTIONS = ["Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap", "SortedSet", "SortedMap", "SlotMap"];
const FAMILY = [/^List(<|$)/, /^Map(<|$)/, /^\(?fun\(|^Function$/, /^Future(<|$)/, ...COLLECTIONS.map((k) => new RegExp(`^${k}(<|$)`))], NODES = new Set(["Element", "Text", "Document", "DocumentFragment"]);
/** `fun(): Int?` is a function that may give null; a function or null is written `(fun(): Int)?`. */
export const nullable = (t) => t.endsWith("?") && !t.startsWith("fun(");
export const bare = (t) => (nullable(t ?? "") ? t.slice(0, -1) : t ?? "");
/** What an `Optional<T>` is: the T, for one that is there; "" for another type. */
export const optionalOf = (t) => (t.startsWith("Optional<") ? t.slice(9, -1) : "");
const KNOWN = /^(Any|Null|Void|Function|U?Int(8|16|32|64)?|Byte|Float(32|64)?|Number|Duration|Angle|String|Bool|Json|Error|Element|Node|Text|DocumentFragment|Event|Document|(__ui\.)?Style|Length|LengthUnit|Worker|WorkerChannel|(ReadList|List|ReadMap|Map|Future|Result|Set|Deque|PriorityQueue|PersistentList|PersistentMap|SortedSet|SortedMap|SlotMap)(<.*)?)$/s;
/** Whether the machine's `$is` knows nothing of a type's name: any value passes there. `names`: those of the module. */
export const unknownTo = (M) => { const names = new Set([...M.classes.flatMap((c) => [c[0], ...c[1]]), ...M.enums.map((e) => e[0])]); return Object.assign((t) => !names.has(t) && t[0] !== "\x1f" && !KNOWN.test(t), { names }); };
let ABOVE = new Map(); // class -> what it extends and implements
export const setAbove = (M) => { ABOVE = new Map(M.classes.map((c) => [c[0], new Set(c[1])])); };
export const passes = (have, want) => {
    if (typeof have !== "string" || typeof want !== "string") return false;
    if (have === want || want === "Any?") return true;
    if (have === "Null") return nullable(want) || want === "Void";
    if (nullable(have) && !nullable(want)) return false;
    have = bare(have); want = bare(want);
    return have === want || want === "Any" || FAMILY.some((k) => k.test(have) && k.test(want)) || (want === "Node" && NODES.has(have) && !ABOVE.has("Node")) || !!ABOVE.get(have)?.has(want);
};
const split = (inner) => { let d = 0; for (let i = 0; i < inner.length; i++) { const c = inner[i]; if ("<(".includes(c)) d++; else if (">)".includes(c) && inner[i - 1] !== "-") d--; else if (c === "," && d === 0) return [inner.slice(0, i), inner.slice(i + 1).trim()]; } return [inner]; };
const element = (t) => { t = bare(t); const m = /^(?:List|Set|ReadList)<(.*)>$/s.exec(t); return m ? m[1] : t === "String" ? "String" : null; };
const entry = (t) => { const m = /^(?:Map|ReadMap|SortedMap)<(.*)>$/s.exec(bare(t)); if (!m) return null; const p = split(m[1]); return p.length === 2 ? p : null; };
const resultOf = (t) => { t = bare(t); if (!t.startsWith("fun(")) return null; let d = 0; for (let i = 3; i < t.length; i++) { if (t[i] === "(") d++; else if (t[i] === ")" && --d === 0) { const r = t.slice(i + 1).replace(/^:\s*/, ""); return r === "" ? null : r; } } return null; };
// An element that a list or a map says is a Float may be an Int: a collection takes an Int there and keeps it as it is.
const inside = (t) => (/^Float\??$/.test(t ?? "") ? null : known(t));
const known = (t) => (t === null || t === undefined || t === "Any" || t === "Any?" ? null : t === "Void" ? "Null" : t);

// The members whose result has one type, whatever the receiver.
export const MEMBERS = { length: "Int", isEmpty: "Bool", contains: "Bool", containsKey: "Bool", startsWith: "Bool", endsWith: "Bool", indexOf: "Int", lastIndexOf: "Int", substring: "String", replace: "String", trim: "String", toUpper: "String", toLower: "String", join: "String", toFixed: "String", repeat: "String", utf8Length: "Int" };
export const DOM = { "std.dom.$Element.getAttribute": "String?", "std.dom.$Element.hasAttribute": "Bool", "std.dom.$Element.value": "String", "std.dom.$Element.checked": "Bool", "std.str": "String", "std.Int": "Int", "std.Float": "Float", "std.len": "Int", "std.typeOf": "String", "std.dom.setTimeout": "Int", "std.dom.setInterval": "Int", "std.dom.document": "Document", "std.dom.window": "Window",
    "std.dom.$Document.createElement": "Element", "std.dom.$Document.createTextNode": "Text", "std.dom.$Document.getElementById": "Element?", "std.dom.$Element.querySelector": "Element?", "std.dom.$Element.querySelectorAll": "List<Element>", "std.dom.$DocumentFragment.querySelectorAll": "List<Element>", "std.dom.$Element.content": "DocumentFragment", "std.dom.$DocumentFragment.cloneNode": "DocumentFragment",
    "std.dom.$DocumentFragment.firstElementChild": "Element?", "std.dom.$Element.firstElementChild": "Element?", "std.dom.$Element.parentElement": "Element?", "std.dom.$Element.clientWidth": "Int", "std.dom.$Element.clientHeight": "Int", "std.dom.$Event.target": "Element?", "std.dom.$Event.key": "String", "std.dom.$Element.children": "List<Element>", "std.dom.$Event.clientX": "Int", "std.dom.$Event.clientY": "Int", "std.dom.$Element.getBoundingClientRect": "DOMRect", "std.dom.$DOMRect.left": "Int", "std.dom.$DOMRect.top": "Int", "std.dom.$DOMRect.width": "Int", "std.dom.$DOMRect.height": "Int", "std.dom.$Event.shiftKey": "Bool", "std.dom.$Event.ctrlKey": "Bool", "std.dom.$Event.altKey": "Bool", "std.dom.$Event.metaKey": "Bool",
    "std.toUtf8": "List<Int>", "std.fromUtf8": "String", "std.now": "Float", "std.json.quote": "String", "std.json.parse": "Json", "std.json.tryParse": "Json?", "std.json.$Json.get": "Json?", "std.json.$Json.at": "Json?", "std.json.$Json.has": "Bool", "std.json.$Json.bool": "Bool", "std.json.$Json.float": "Float", "std.json.$Json.int": "Int", "std.json.$Json.text": "String", "std.json.$Json.length": "Int",
    "std.json.$Json.isArray": "Bool", "std.json.$Json.isNull": "Bool", "std.json.$Json.isNumber": "Bool", "std.json.$Json.isObject": "Bool", "std.json.$Json.isString": "Bool", "std.json.$Json.items": "List<Json>", "std.json.$Json.keys": "List<String>",
    "std.dom.$Event.currentTarget": "Element?", "std.dom.$Event.code": "String", "std.dom.$Event.button": "Int", "std.dom.$Event.deltaX": "Int", "std.dom.$Event.deltaY": "Int", "std.dom.$Window.innerHeight": "Int", "std.dom.$Window.innerWidth": "Int", "std.dom.$DOMRect.bottom": "Int", "std.dom.$DOMRect.right": "Int", "std.dom.$Element.offsetHeight": "Int", "std.dom.$Element.offsetWidth": "Int", "std.dom.$Element.offsetLeft": "Int", "std.dom.$Element.offsetTop": "Int",
    "std.dom.$Element.tagName": "String", "std.dom.$Element.hidden": "Bool", "std.dom.$Element.disabled": "Bool", "std.dom.$Element.closest": "Element?", "std.dom.$Document.activeElement": "Element?", "std.dom.$Document.querySelector": "Element?", "std.dom.$Document.querySelectorAll": "List<Element>", "std.dom.$Element.classList": "DOMTokenList", "std.dom.$Element.style": "CSSStyleDeclaration", "std.dom.$DOMTokenList.contains": "Bool", "std.dom.$Element.toggleAttribute": "Bool", "std.dom.send": "Null", "std.dom.onMessage": "Null" };

const all = (P) => [P.top, ...P.funcs];
const ends = new Set(["Return", "Throw", "Halt"]);

/** `exported`: the functions the page may call by their name, with anything. */
export function infer(P, { trust = false, exported = [] } = {}) {
    const level = 1, LIST = /^(List|String)(<|$)/, MAP = /^Map(<|$)/, item = (t) => (trust ? inside(t) : null), open = new Set(exported);
    const { M } = P, K = M.consts, types = M.types ?? [];
    const ofConst = (v) => (v === null ? "Null" : typeof v === "string" ? "String" : typeof v === "boolean" ? "Bool" : typeof v === "number" ? "Int" : v.F !== undefined ? "Float" : v.I !== undefined ? "Int" : null);
    setAbove(M);
    all(P).forEach((f, x) => { f.index = x - 1; f.parent = undefined; });
    for (const f of all(P)) for (const c of f.code) if (c.o === "MakeClosure") { const g = P.funcs[c.a]; g.parent = g.parent === undefined || g.parent === f ? f : null; g.closure = true; }
    // Where a captured variable lives: [function, local] or a global.
    const origin = (f, up) => { for (let g = f, u = up; g?.parent; ) { const [kind, slot] = g.caps[u]; if (kind === 0) return `${g.parent.index}:${slot}`; if (kind !== 1) return `g${slot}`; g = g.parent; u = slot; } return null; };
    const methods = new Set(M.classes.flatMap((c) => Object.values(c[3])));
    const facts = new Map(); // what is stored in each place, joined over the program
    let changed = false;
    const learn = (place, t) => { if (place === null) return; const was = facts.get(place), now = join(was, t === undefined ? null : t); if (now !== was) { facts.set(place, now); changed = true; } };
    const fact = (place) => (level === 0 || place === null ? null : facts.get(place)); // undefined: nothing seen yet
    M.classes.forEach((c, x) => c[2].forEach((d, i) => learn(`c${x}.${i}`, d[2] ? null : ofConst(d[1]) === "Null" ? "Null" : ofConst(d[1]))));

    const run = (f) => {
        const c = f.code, n = c.length, IN = new Array(n), cell = new Set(f.cells), at = (slot) => `${f.index}:${slot}`;
        const typed = (i) => (f.pt[i] !== undefined && f.pt[i] >= 0 ? known(types[f.pt[i]]) : methods.has(f.index) || f.closure || open.has(f.name) || (M.errors ?? []).includes(f.index) ? null : fact(`p${f.index}.${i}`));
        const start = { l: Array.from({ length: f.locals }, (_, i) => (i < f.params ? typed(i) : "Null")), s: [] };
        for (const s of f.cells) if (s < f.params) learn(at(s), typed(s));
        const meet = (i, st) => {
            const old = IN[i];
            if (!old) { IN[i] = { l: st.l.slice(), s: st.s.slice() }; return true; }
            let ch = false;
            for (const k of ["l", "s"]) for (let j = 0; j < old[k].length; j++) { const t = join(old[k][j], st[k][j]); if (t !== old[k][j]) { old[k][j] = t; ch = true; } }
            return ch;
        };
        const work = [0]; meet(0, start);
        const step = (x, st) => {
            const s = st.s, pop = (k = 1) => { for (let j = 0; j < k; j++) s.pop(); }, push = (t) => s.push(t);
            switch (x.o) {
                case "LoadConstant": push(ofConst(K[x.a])); break;
                case "LoadGlobal": push(fact(`g${x.a}`)); break;
                case "StoreGlobal": learn(`g${x.a}`, s.pop()); break;
                case "LoadLocal": push(cell.has(x.a) ? fact(at(x.a)) : st.l[x.a]); break;
                case "StoreLocal": { const t = s.pop(); if (cell.has(x.a)) learn(at(x.a), t); else st.l[x.a] = t; break; }
                case "LoadUpvalue": push(fact(origin(f, x.a))); break;
                case "StoreUpvalue": learn(origin(f, x.a), s.pop()); break;
                // A reference: a type "&place" while it is on the stack, so that what is stored through it is learnt.
                case "CreateLocalReference": push({ place: cell.has(x.a) ? at(x.a) : null, local: cell.has(x.a) ? -1 : x.a, t: cell.has(x.a) ? fact(at(x.a)) : st.l[x.a] }); break;
                case "CreateGlobalReference": push({ place: `g${x.a}`, local: -1, t: fact(`g${x.a}`) }); break;
                case "CreateUpvalueReference": push({ place: origin(f, x.a), local: -1, t: fact(origin(f, x.a)) }); break;
                case "CreateObjectFieldReference": pop(); push({ place: `c${x.b}.${x.a}`, local: -1, t: fact(`c${x.b}.${x.a}`) }); break;
                case "CreateNativePropertyReference": pop(); push({ place: null, name: K[x.a], local: -1, t: null }); break;
                case "CreateIndexReference": { pop(); const r = s.pop(), e = entry(r); push({ place: null, local: -1, t: e ? item(e[1]) : item(element(r)) }); break; }
                case "LoadReference": push(s.pop()?.t ?? null); break;
                case "StoreReference": case "StoreReferenceDiscard": { const t = s.pop(), r = s.pop(); if (r?.place) learn(r.place, t); if (r?.name) M.classes.forEach((c, i) => c[2].forEach((d, j) => { if (d[0] === r.name) learn(`c${i}.${j}`, null); })); if (r && r.local >= 0) st.l[r.local] = t; if (x.o === "StoreReference") push(t); break; }
                case "CheckType": case "CastType": { const have = s.pop(), want = known(K[x.a]); push(have && want && have !== want && passes(have, want) ? have : want); break; }
                case "TypeIs": case "Not": case "ToBoolean": case "IsEnumVariant": pop(); push("Bool"); break;
                case "CopyValue": break;
                case "Duplicate": push(s[s.length - 1]); break;
                case "Add": case "Subtract": case "Multiply": case "Divide": case "Remainder": {
                    const b = s.pop(), a = s.pop();
                    push(a === undefined || b === undefined ? undefined : x.o === "Add" && a === "String" && b === "String" ? "String" : a === "Int" && b === "Int" ? (x.o === "Divide" ? null : "Int") : NUMBER.has(a) && NUMBER.has(b) ? "Float" : null);
                    break;
                }
                case "Negate": { const a = s.pop(); push(a === undefined || NUMBER.has(a) ? a : null); break; }
                case "Equal": case "NotEqual": case "Less": case "LessOrEqual": case "Greater": case "GreaterOrEqual": pop(2); push("Bool"); break;
                case "JumpIfFalse": pop(); break;
                case "CallFlet": { const args = s.splice(s.length - x.b, x.b), g = P.funcs[x.a]; args.forEach((t, i) => learn(`p${x.a}.${i}`, t)); push(g.rt >= 0 ? known(types[g.rt]) : fact(`r${x.a}`)); break; }
                case "CallObjectMethod": case "CallNativeMethod": {
                    const args = s.splice(s.length - x.b, x.b), r = s.pop(), name = K[x.a], e = entry(r), l = element(r);
                    if (r === undefined) { push(undefined); break; }
                    push(r !== null && MEMBERS[name] && (LIST.test(bare(r)) || MAP.test(bare(r))) ? MEMBERS[name] : e && name === "get" ? (args.length > 1 ? item(e[1]) : e[1].endsWith("?") ? item(e[1]) : item(e[1]) && item(e[1]) + "?") : bare(r).startsWith("List<") && (name === "pop" || name === "removeAt" || name === "first" || name === "last") ? item(l) : ["add", "clear", "sort"].includes(name) && r !== null && LIST.test(bare(r)) ? "Null" : name === "remove" && e ? "Bool" : null);
                    break;
                }
                case "GetNativeProperty": { const r = s.pop(), name = K[x.a]; push(r === undefined ? undefined : r !== null && MEMBERS[name] && (LIST.test(bare(r)) || MAP.test(bare(r))) ? MEMBERS[name] : null); break; }
                case "CallNative": pop(x.b); push(DOM[M.natives[x.a]] ?? null); break;
                case "CreateObject": push(M.classes[x.a][0]); break;
                case "CreateError": pop(x.a === 2 ? 2 : 1); push("Error"); break;
                case "GetObjectField": pop(); push(fact(`c${x.b}.${x.a}`)); break;
                case "SetObjectField": case "InitializeObjectField": { const t = s.pop(); pop(); learn(`c${x.b}.${x.a}`, t); push(t); break; }
                case "GetRecordField": pop(); push(fact(`d${x.b}.${x.a}`)); break;
                case "MakeRecord": { const v = s.splice(s.length - x.b, x.b); v.forEach((t, i) => learn(`d${x.a}.${i}`, M.records[x.a][2].includes(i) && t === "Int" ? "Float" : t)); push(M.records[x.a][3]); break; }
                case "UpdateRecordField": { const t = s.pop(); learn(`d${x.b}.${x.a}`, t); break; }
                case "CopyRecord": break;
                case "GetEnumPayload": pop(); push(null); break;
                case "MakeEnum": pop(M.enums[x.a][2][x.b]); push(M.enums[x.a][0]); break;
                case "CreateList": { const v = s.splice(s.length - x.a, x.a); push(v.length && v.every((t) => t && t === v[0] && typeof t === "string") ? `List<${v[0]}>` : "List"); break; }
                case "CreateMap": pop(2 * x.a); push("Map"); break;
                case "GetIndex": { pop(); const r = s.pop(), e = entry(r); push(r === undefined ? undefined : e ? item(e[1]) : item(element(r))); break; }
                case "SetIndex": { const t = s.pop(); pop(2); push(t); break; }
                case "SliceList": { pop(3); break; }
                case "GetIterationVersion": pop(); push(null); break;
                case "GetIterationCount": pop(2); push("Int"); break;
                case "GetIterationItem": { pop(2); const r = s.pop(), e = entry(r); push(r === undefined ? undefined : e ? item(e[0]) : item(element(r))); break; }
                case "GetIterationValue": { pop(2); const e = entry(s.pop()); push(e ? item(e[1]) : null); break; }
                case "Pop": pop(); break;
                case "MakeClosure": { const g = P.funcs[x.a], r = g.rt >= 0 ? types[g.rt] : null; push(`fun(${g.pt.map((t) => (t >= 0 ? types[t] : "Any")).join(", ")})${r ? ": " + r : ""}`); break; }
                case "CallValue": { pop(x.b); { const g = s.pop(); push(trust ? known(resultOf(g)) : null); } break; }
                case "CreateCollection": if (x.b === 1) pop(); push(null); break;
                case "CreateFuture": push("Future"); break;
                case "CompleteFuture": pop(2); break;
                case "CompletedFuture": pop(); push("Future"); break;
                case "FutureThen": pop(2); break;
                case "AppendChildren": pop(2); break;
                case "Return": learn(`r${f.index}`, s.pop()); break;
                case "Throw": if (x.a !== 1) pop(); break;
                default: break; // Jump, Halt, EnterTry, LeaveTry, LeaveCatch, FreshLocalCell, FreshGlobalCell, CheckRangeStep
            }
        };
        while (work.length) {
            const i = work.pop();
            if (i >= n) continue;
            const st = { l: IN[i].l.slice(), s: IN[i].s.slice() }, x = c[i];
            if (x.o === "EnterTry") { const h = { l: st.l.map(() => null), s: [...st.s.map(() => null), null] }; if (meet(x.a, h)) work.push(x.a); }
            step(x, st);
            if (ends.has(x.o)) continue;
            if (JUMPS.has(x.o) && x.o !== "EnterTry" && meet(x.a, st)) work.push(x.a);
            if (x.o !== "Jump" && meet(i + 1, st)) work.push(i + 1);
        }
        f.IN = IN;
    };
    const CLASSES = new Set(M.classes.map((c) => c[0]));
    let rounds = 0;
    do { changed = false; for (const f of all(P)) run(f); rounds++; } while (changed && level > 0 && rounds < 30);
    // What nothing was ever stored in: not known, and for a reader of these results a plain null.
    for (const f of all(P)) for (const st of f.IN) if (st) { st.s = st.s.map((t) => (t === undefined || (t && typeof t === "object") ? null : t)); st.l = st.l.map((t) => t ?? null); }
    // A function whose every end gives null has nothing to say.
    for (const f of P.funcs) { const r = f.code.flatMap((x, i) => (x.o === "Return" && f.IN[i] ? [f.IN[i].s[f.IN[i].s.length - 1]] : [])); f.void = r.length > 0 && r.every((t) => t === "Null"); }
    P.typeRounds = rounds;
    return P;
}
