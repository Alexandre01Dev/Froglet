// js.mjs: a built module as JavaScript written for its size (a prototype). The instructions become nested code (tree.mjs),
// that code its short form (shorten.mjs), and the runtime is taken by use (link.mjs).
//
//   import { emit } from "./js.mjs"; emit(P, runtimePieces, {call: [names] or null}) -> {text, parts}
//
// What is kept, because a program can show it: the checks whose type is not known when the page is built, the errors with their
// codes and their words, Ints past 2^53, Floats apart from Ints, the version of a collection while a loop goes through it.
import { bin, call, isBool, js, lit, NIL, not, read, tree, under } from "./tree.mjs";
import { count, counters, declare, free, heads, lists, shorten } from "./shorten.mjs";
import { inline } from "./inline.mjs";
import { link, member, names, rename } from "./link.mjs";
import { writeFileSync } from "node:fs";
import { bare as base, nullable, passes } from "./types.mjs";
import { parse, print, reach, squeeze } from "./ast.mjs";

const OFF = new Set((process.env.OFF ?? "").split(",")), on = (idea) => !OFF.has(idea); // OFF=loops,inline,...: each idea can be left out, to know what it gives

const quote = (s) => JSON.stringify(s).replace(/\u2028/g, "\\u2028").replace(/\u2029/g, "\\u2029");
const name = (k) => "$$" + k.replace(/\W/g, "_"); // something of the module: its letters are chosen at the end
const PREC = { "??": 4, "||": 4, "&&": 5, "==": 9, "!=": 9, "===": 9, "!==": 9, "<": 10, "<=": 10, ">": 10, ">=": 10, "+": 12 };
const orNull = (e) => bin("??", e, NIL); // a page call or a Map gives undefined where Froglet has null
const some = (t) => typeof t === "string" && !nullable(t) && t !== "Null"; // known, and never null
const NUMBER = new Set(["Int", "Float"]);

// The helpers this form needs besides those of the runtime.
const OWN = {
    _kx: '(v,t)=>$E("FLET2005",`Expected a value of type \'${$dn(t)}\', found \'${$ty(v)}\'${v instanceof $R?" (record type identity does not match)":""}.`)',
    _ck: '(v,t)=>!$is(v,t)&&!(v===null&&t=="Any")?_kx(v,t):$fa(v,t)',
    _kS: 'v=>typeof v=="string"?v:_kx(v,"String")', _kI: 'v=>$I(v)?v:_kx(v,"Int")', _kB: 'v=>typeof v=="boolean"?v:_kx(v,"Bool")',
    _kF: 'v=>v instanceof $F?v:$I(v)?new $F(Number(v)):_kx(v,"Float")', _kn: "(v,t)=>v==null?_kx(v,t):v", _kf: '(v,t)=>typeof v=="function"?v:_kx(v,t)', _kl: "(v,t)=>Array.isArray(v)?v:_kx(v,t)",
    _co: '(v,t)=>{if(!$is(v,t)){const n=$ty(v);$E("FLET2012",v===null?`Cannot cast null to \'${$dn(t)}\'.`:`Cannot cast ${"AEIOU".includes(n[0])?"an":"a"} \'${n}\' to \'${$dn(t)}\'.`)}return v}',
    _px: '(v,t,i,n)=>$E("FLET2005",`Argument ${i} of \'${n}\' expects \'${$dn(t)}\', but received \'${$ty(v)}\'.`)',
    _pa: "(v,t,i,n)=>$is(v,t)?$fa(v,t):_px(v,t,i,n)", _pS: '(v,i,n)=>typeof v=="string"?v:_px(v,"String",i,n)', _pI: '(v,i,n)=>$I(v)?v:_px(v,"Int",i,n)',
    _rc: '(v,t,n)=>$is(v,t)?$fa(v,t):$E("FLET2006",`Function \'${n}\' expects return type \'${$dn(t)}\', but returned \'${$ty(v)}\'.`)',
    _th: 'v=>new $Thr(v&&(v.e===1||v instanceof $O)?v:$er("FLET4000",$S(v)))', _cm: "(o,n,...a)=>o.c.m[n](o,...a)",
    _gi: '(c,i)=>c instanceof $Q?QF.g(c,i):c instanceof Map?$my(c,i):typeof c=="string"?_gs(c,i):$gi(c,i)', _gs: '(c,i)=>(i=$ix(c.length,i))<0?$E("FLET2501","String index must be an Int within bounds."):c[i]',
    _si: '(c,i,v)=>c instanceof $Q?QF.w(c,i,v):c instanceof Map&&$ko(i)?$mz(c,"set",i,v):$si(c,i,v)',
    _lg: '(c,i)=>(i=$ix(c.length,i))<0?$E("FLET2501","List index must be an Int within bounds."):c[i]', _mu: "(c,k,x)=>{c.set(k,x);$V(c);return x}",
    _mi: "(c,k)=>c.has(k)?c.get(k):$E(\"FLET2502\",`Map does not contain key '${k}'.`)", _mt: "(c,k)=>c.has(k)?c.get(k):$E(\"FLET2502\",`Map does not contain key '${_ss(k)}'.`)", _ls: '(c,i,v)=>(i=$ix(c.length,i))<0?$E("FLET2501","List index must be an Int within bounds."):(c[i]=v,$V(c),v)',
    _lv: "c=>c.v|0", _lc: '(c,v)=>(c.v|0)!==v?$E("FLET2504","A collection cannot be modified while it is being iterated."):c.length', _li: "(c,i,v)=>(_lc(c,v),c[i])",
    // What a loop does itself: each turn first sees that nobody changed the collection.
    _il: "function*(c){let v=c.v|0;for(let i=0;i<_lc(c,v);)yield c[i++]}", _it: "function*(c){let v=$iv(c);for(let i=0;i<$ic(c,v);)yield $ii(c,i++,v)}", _ia: "function*(c){let v=_iv(c);for(let i=0;i<_ic(c,v);)yield _ii(c,i++,v)}",
    _iv: "c=>c instanceof $Q?c.v:$iv(c)", _ic: "(c,v)=>c instanceof $Q?c.v!==v?$ic(c,v):QF.n(c):$ic(c,v)", _ii: "(c,i,v)=>c instanceof $Q?c.v!==v?$ic(c,v):QF.s(c)[i]:$ii(c,i,v)",
    _iw: '(c,i,v)=>c instanceof $Q&&(c.q=="SortedMap"||c.q=="PersistentMap")?c.v!==v?$ic(c,v):c.q=="SortedMap"?c.x[i]:$pe(c)[i][1]:c instanceof Map?$iw(c,i,v):$E("FLET2503",`Type \'${$ty(c)}\' has no values to iterate: for (key, value in …) takes a Map, SortedMap or PersistentMap.`)',
    _mm: "(...l)=>{const m=new Map;for(let i=0;i<l.length;i+=2)m.set($kc(l[i]),l[i+1]);return m}", _ms: "(...l)=>{const m=new Map;for(let i=0;i<l.length;i+=2)m.set(l[i],l[i+1]);return m}",
    _qz: '(k,s)=>{const c=$qz(k);if(s!==undefined){if(s instanceof $Q&&s.q==c.q)return s;if(k==3)c.l=Array.isArray(s)?s.slice():s instanceof $Q&&(s.q=="Set"||s.q=="Deque")?$qs(s).slice():$E("FLET2503",`A PersistentList cannot be built from a value of type \'${$tq(s)}\'.`);else if(s instanceof Map)for(const[k,x]of s)c.k.set($hk(k),[k,x]);else $E("FLET2503",`A PersistentMap cannot be built from a value of type \'${$tq(s)}\'.`)}return c}',
    _cf: '(f,r)=>{if(!(f instanceof $W))$E("FLET9040","COMPLETE_FUTURE expects a Future.");if(f.r)$E("FLET2031","This Future is already complete; its completer can complete it only once.");$wc(f,r)}',
    _cd: '(v,a)=>{if(a==1&&!$is(v,"Error"))$E("FLET2033",`Future.failed needs an Error, but received ${$tq(v)}.`);const f=new $W;f.r=$wd(a!=1,v);if(a==1)$wu(f);return f}',
    _ev: "(v,d,k)=>v instanceof $N&&v.d===d&&v.k===k", _ne: "v=>v instanceof $Y?new $Y(-v.f,v.u):$N0(v)", _cr: "r=>new $R(r.d,r.v.slice())",
    _ss: 'v=>v.length<16371?v:v.slice(0,/[\\ud800-\\udbff]/.test(v[16369])?16369:16370)+"<output-limit>"',
    _pr: "(...a)=>{console.log(a.map($Sh).join(\" \"));return null}",
    _fail: 'x=>{const e=$te(x);console.error("froglet: "+(e instanceof $O?$S($mem(e,"code",[],true))+": "+$S($mem(e,"message",[],true)):$msg(e)));throw x}',
    _ca: '(v,t)=>t=="Any"||t=="Any?"||(t=="Error"?v.e===1||v instanceof $O&&$is(v,"Error"):$is(v,t))',
};

export function emit(P, R, { exported = [], texts = 20 } = {}) {
    const { M } = P, K = M.consts, types = M.types ?? [], used = new Set(), own = new Map(Object.entries(OWN).map(([n, t]) => [n, { name: n, text: t, kind: "const" }]));
    const use = (n) => (used.add(n), n), fc = (n, a, c = 3) => call(use(n), a, c);
    const CLASS = new Map(M.classes.map((c, i) => [c[0], i])), ENUM = new Map(M.enums.map((e, i) => [e[0], i])), RECORD = new Map(M.records.map((r, i) => [r[3], i]));
    const structs = M.classes.some((c) => c[4]), kinds = new Map(); // which classes a value of a type may be
    const below = (t) => { if (!kinds.has(t)) kinds.set(t, M.classes.flatMap((c, i) => (c[0] === t || c[1].includes(t) ? [i] : []))); return kinds.get(t); };
    const dynamic = new Set(), classUsed = new Set(), enumUsed = new Set(), recordUsed = new Set(), variants = new Set(), funcUsed = new Set();
    let anyMember = false;
    const asked = new Set(["Error"]); // the types that some check or test names
    const globals = []; const global = (i) => (globals[i] ??= { global: true, slot: i, shared: true, of: null });
    const plainEnum = (t) => ENUM.has(t) && M.enums[ENUM.get(t)][2].every((n) => n === 0);
    const kept = (t) => { t = base(t); if (["String", "Bool", "Null", "Element", "Text", "Document", "Window", "DocumentFragment", "Event"].includes(t) || t.startsWith("fun(") || plainEnum(t)) return true; const c = below(t); return c.length > 0 && c.every((i) => !M.classes[i][4] && M.classes[i][3].equals === undefined); };
    const float = (e, t) => (e.k === "lit" && e.F !== undefined ? { k: "lit", t: String(e.F), v: e.F, c: 0 } : base(t) === "Float" ? js(18, 2, [e, 18], ".f") : e);
    const maybeStruct = (t) => { if (!structs) return false; if (t === null || t === undefined) return true; const b = base(t), c = below(b); return b === "Any" || c.some((i) => M.classes[i][4]); };
    // A key that is itself in the Map: a Float, a record or an object is looked up by what it holds.
    const plainKey = (t) => ["String", "Int", "Bool", "Null"].includes(base(t ?? ""));
    // What a function is given and gives, where the caller does not know it: who calls it.
    const called = new Map(), loose = new Set([...exported.map((n) => P.funcs.findIndex((f) => f.name === n)), M.app, M.start, ...(M.errors ?? []), ...M.classes.flatMap((c) => Object.values(c[3]))]);
    for (const f of [P.top, ...P.funcs]) f.code.forEach((x, i) => { if (x.o === "CallFlet") { const s = f.IN[i]?.s; if (s) (called.get(x.a) ?? called.set(x.a, []).get(x.a)).push(s.slice(s.length - x.b)); } if (x.o === "MakeClosure") loose.add(x.a); });
    const sure = (i, p) => P.param ? !P.flow.canFail(P.param(i, p), types[P.funcs[i].pt[p]]) : !loose.has(i) && (called.get(i) ?? []).every((s) => passes(s[p], types[P.funcs[i].pt[p]]));

    // A member of a value whose kind is not known when the page is built: one function for each name, which asks only the kinds
    // of values that have such a member. The rest ($mem without its members of String, List, Map and numbers) stands behind it.
    const anyOf = (n, argc, prop) => {
        const k = `_any_${n.replace(/\W/g, (c) => "$" + c.charCodeAt(0))}_${argc}${prop ? "p" : ""}`; // an overload is written name(Type)
        dynamic.add(n);
        if (own.has(k)) return k;
        anyMember = true;
        const ps = Array.from({ length: argc }, (_, i) => "pqzwxyuvst"[i] ?? `p${i}`), branches = [];
        const add = (test, kind) => {
            const text = member(R, kind, n, argc); if (!text) return;
            const one = /^(?:o|\([^)]*\))=>([^{][\s\S]*)$/.exec(text);
            let body = one?.[1];
            if (!body) { const h = `${kind}_${n}_${argc}`; own.set(h, { name: h, text, kind: "const" }); body = `${h}(${["o", ...ps].join(",")})`; }
            const before = branches.find((b) => b[1] === body); if (before) before[0] += `||${test}`; else branches.push([test, body]);
        };
        add('typeof o=="string"', "String"); add("Array.isArray(o)", "List");
        if (argc && ["containsKey", "get", "set", "remove"].includes(n)) branches.push(["o instanceof Map&&$ko(p)", `$mz(o,"${n}",p,${argc > 1 ? "q" : "null"})`]);
        add("o instanceof Map", "Map"); add("o instanceof $F||$I(o)", "Number");
        const rest = `_rest(o,"${n}",[${ps.join(",")}],${prop})`;
        if (!own.has("_rest")) own.set("_rest", { name: "_rest", text: restOf(R.get("$mem").text), kind: "const" });
        own.set(k, { name: k, text: `${argc ? `(${["o", ...ps].join(",")})` : "o"}=>${branches.map(([q, b]) => `${q}?${b}:`).join("")}${rest}`, kind: "const" });
        return k;
    };
    // What `$is` answers for one type, written for that type alone: a page has the tests of the types it asks for.
    const TYPES = new Set(M.classes.flatMap((c) => [c[0], ...c[1]]).concat(M.enums.map((e) => e[0]))), DOMT = R.get("DOMT").text;
    const test = (t) => {
        if (t.startsWith("fun(") || (t[0] === "(" && !t.endsWith("?")) || (t === "Function" && !TYPES.has(t))) return 'typeof v=="function"';
        if (t.endsWith("?") && !t.startsWith("fun(")) return `v===null||${test(t.slice(0, -1).replace(/^\((fun\(.*)\)$/, "$1"))}`;
        if (t === "Any") return "v!==null";
        if (t === "Null" || t === "Void") return "v===null";
        const own1 = below(t).filter((i) => classUsed.has(i)), object = own1.length ? (own1.length === 1 ? `v instanceof $O&&v.c===${name(`c${own1[0]}`)}` : `v instanceof $O&&(v.c.n==${quote(t)}||v.c.a.includes(${quote(t)}))`) : "";
        const or = (x) => (object ? `${object}||${x}` : x);
        if (t[0] === "\x1f") { const i = M.records.findIndex((r) => r[3] === t.slice(0, t.indexOf("\x1e"))); return i < 0 || !recordUsed.has(i) ? "false" : `v instanceof $R&&v.d===${name(`r${i}`)}`; }
        if (ENUM.has(t) && !t.startsWith("Result")) return enumUsed.has(ENUM.get(t)) ? `v instanceof $N&&v.d===${name(`e${ENUM.get(t)}`)}` : "false";
        const base1 = { Int: "$I(v)", Int64: "$I(v)", Float: "$I(v)||v instanceof $F", Float64: "$I(v)||v instanceof $F", Number: "$I(v)||v instanceof $F", String: 'typeof v=="string"', Bool: 'typeof v=="boolean"', Error: "v!==null&&v.e===1" }[t];
        if (base1) return or(base1);
        if (/^(Read)?List(<|$)/.test(t)) return "Array.isArray(v)";
        if (/^(Read)?Map(<|$)/.test(t)) return "v instanceof Map";
        if (/^Future(<|$)/.test(t)) return "v instanceof $W";
        if (/^(Set|Deque|PriorityQueue|SortedSet|SortedMap|SlotMap|PersistentList|PersistentMap)(<|$)/.test(t)) return `v instanceof $Q&&v.q=="${t.split("<")[0]}"`;
        if (TYPES.has(t)) return object || "false";
        const dom = new RegExp(`[{,]\\s*${t.replace(/\W/g, "\\$&")}:\\(\\)=>typeof (\\w+)!="undefined"\\?\\1:null`).exec(DOMT);
        if (dom) return `v instanceof ${dom[1]}`;
        if (t === "Style" || t === "__ui.Style") return 'typeof v=="string"';
        return `_isAny(v,${quote(t)})`;
    };
    // A text that shows is cut like every value that shows, at 16384 characters.
    const cutText = (e) => (e.k === "lit" ? e : fc("_ss", [e], e.c));
    /** The value sets of the instruction being written: `d` places under the top of the stack. */
    const setAt = (d) => { const [f, i] = X.at ?? [], s = f?.sets?.[i]?.s; return s && s[s.length - 1 - d]; };
    // Whether the value on top of the stack, whose type is written `t`, passes the check of `want` as it is.
    const fits = (t, want) => passes(t, want) || (P.flow && setAt(0) !== undefined && !setAt(0).ref && !P.flow.canFail(setAt(0), want));
    const textsAt = (d) => (on("literals") && P.flow ? P.flow.texts(setAt(d)) : null), insideAt = (d) => (P.flow ? P.flow.inside(setAt(d)) : null);
    const attribute = { url: new Set(), css: false, value: false }; // what the attributes named in the program need checked
    const SAFE = (n) => /^[A-Za-z_:][-A-Za-z0-9_:.]{0,255}$/.test(n) && !/^on/i.test(n) && !/^(srcdoc|formaction)$/i.test(n), URLS = /^(href|src|srcset|imagesrcset|action|poster|data|background|cite|ping|codebase|manifest|longdesc|lowsrc|dynsrc|archive|classid|icon|profile|usemap)$/i;
    const X = {
        P, global, run: fc, loops: on("loops"),
        constant(k) { const v = K[k]; if (v === null || typeof v !== "object") return lit(v); if (v.F !== undefined) { used.add("$F"); return { k: "lit", t: `new $F(${Number(v.F) === Infinity ? "Infinity" : Object.is(Number(v.F), -0) ? "-0" : Number(v.F)})`, v: { F: v.F }, F: Number(v.F), c: 0, p: 19 }; } if (v.I !== undefined) return { k: "lit", t: `${v.I}n`, v: BigInt(v.I), c: 0 }; used.add("$Y"); return { k: "lit", t: `new $Y(${v.L},${quote(v.U)})`, v, c: 0, p: 19 }; },
        truth(e, t) { const b = base(t); if (["String", "Int", "Element", "Event", "Text", "Document", "Window"].includes(b) || b.startsWith("fun(") || below(b).length || RECORD.has(b) || ENUM.has(b)) return { k: "un", o: "!", bool: true, c: e.c, e: { k: "un", o: "!", bool: true, e, c: e.c } }; return { ...fc("$tb", [e], Math.max(2, e.c)), bool: true }; },
        check(e, want, have) {
            if (want === "Any" || fits(have, want)) return e;
            if (want === "Float" && e.k === "lit" && typeof e.v === "number") { used.add("$F"); return { k: "lit", t: `new $F(${e.t})`, v: { F: String(e.v) }, F: e.v, c: 0, p: 19 }; }
            if (want === "Float" && have === "Int") { used.add("$F"); return js(19, 0, "new $F(", [e, 2], ")"); }
            if (have === want + "?") return fc("_kn", [e, lit(want)]);
            asked.add(want);
            const one = { String: "_kS", Int: "_kI", Bool: "_kB", Float: "_kF" }[want];
            if (one) return fc(one, [e]);
            if (want.startsWith("fun(")) return fc("_kf", [e, lit(want)]);
            if (/^List(<|$)/.test(want) && !want.endsWith("?")) return fc("_kl", [e, lit(want)]);
            return fc("_ck", [e, lit(want)]);
        },
        cast: (e, want) => (asked.add(want), fc("_co", [e, lit(want)])),
        is(e, t, have) {
            asked.add(t);
            if (t === "String") return js(9, 0, "typeof ", [e, 15], '=="string"');
            if (t === "Bool") return js(9, 0, "typeof ", [e, 15], '=="boolean"');
            if (t === "Int") return fc("$I", [e], e.c);
            if (have === t + "?") return bin("!=", e, NIL);
            if (/^List(<|$)/.test(t)) return call("Array.isArray", [e], e.c);
            return fc("$is", [e, lit(t)], Math.max(e.c, 2));
        },
        // A function that always gives null gives nothing: whoever reads its result reads null.
        nothing: (e) => ({ k: "seq", a: [e, NIL], c: 3 }),
        copy: (e, t) => (maybeStruct(t) ? fc("$sv", [e], Math.max(e.c, 2)) : e),
        arithmetic(o, l, r, tl, tr) {
            if (o === "+" && tl === "String" && tr === "String") {
                if (r.k === "bin" && r.text && r.l.k === "lit" && r.l.v === "") r = r.r; // "a" + ("" + n)
                if (l.k === "lit" && l.v === "" && r.k !== "bin") return r.str ? r : { ...bin("+", l, r), text: true };
                return { ...bin("+", l, r), text: true };
            }
            if (tl === "Int" && tr === "Int") { if (l.k === "lit" && r.k === "lit" && typeof l.v === "number" && typeof r.v === "number" && "+-*".includes(o)) { const v = o === "+" ? l.v + r.v : o === "-" ? l.v - r.v : l.v * r.v; if (Number.isSafeInteger(v)) return lit(v); } return fc({ "+": "$a", "-": "$s", "*": "$m", "/": "$d", "%": "$r" }[o], [l, r], "+-*".includes(o) ? 0 : 3); }
            if (NUMBER.has(tl) && NUMBER.has(tr) && o !== "/" && o !== "%" && (tl === "Float" || l.k === "lit") && (tr === "Float" || r.k === "lit")) { used.add("$F"); const p = o === "*" ? 13 : 12; return js(19, 0, "new $F(", [float(l, tl), p], o, [float(r, tr), p + 1], ")"); }
            return fc("$xa", [lit(o), l, r]);
        },
        negate: (e, t) => (t === "Int" ? fc("$n", [e], e.c) : t === "Float" ? (used.add("$F"), js(19, 0, "new $F(-", [float(e, t), 15], ")")) : fc("_ne", [e])),
        equal(l, r, tl, tr) {
            if (l === NIL || (l.k === "lit" && l.v === null)) [l, r] = [r, l];
            if (r.k === "lit" && r.v === null) return bin("==", l, NIL);
            if ((base(tl) === "Int" && base(tr) === "Int") || kept(tl) || kept(tr)) return bin("===", l, r);
            return { ...fc("$xe", [l, r], Math.max(2, l.c, r.c)), bool: true };
        },
        order(o, l, r, tl, tr) {
            if ((tl === "Int" && tr === "Int") || (tl === "String" && tr === "String")) return bin(o, l, r);
            if (NUMBER.has(tl) && NUMBER.has(tr)) return bin(o, float(l, tl), float(r, tr));
            return bin(o, fc("$cmp", [l, r]), lit(0));
        },
        callFunction(i, args, ts, dropped) { funcUsed.add(i); const e = call(name(`f${i}`), args); e.to = P.funcs[i]; return P.funcs[i].void && !dropped ? X.nothing(e) : e; },
        method(r, n, args, t, targs, dropped) {
            const b = base(t), is = some(t);
            if (is && below(b).length) {
                const all = new Set(below(b).map((i) => M.classes[i][3][n]));
                if (all.size === 1 && !all.has(undefined)) { const [i] = all; return X.callFunction(i, [r, ...args], null, dropped); }
                dynamic.add(n); const e = fc("_cm", [r, lit(n), ...args]); return [...all].every((i) => i === undefined || !P.funcs[i].void) || dropped ? e : orNull(e);
            }
            const kind = is && (b === "String" ? "String" : /^List(<|$)/.test(b) ? "List" : /^Map(<|$)/.test(b) && (!targs.length || plainKey(targs[0]) || !["containsKey", "get", "set", "remove"].includes(n)) ? "Map" : null);
            if (is && /^Map(<|$)/.test(b) && !kind) { own.set("_mz", { name: "_mz", text: "(o,n,p,q)=>$ko(p)?$mz(o,n,p,q):n==\"containsKey\"?$mh(o,p):n==\"set\"?$ms(o,p,q):n==\"remove\"?$mr(o,p):$mg(o,p,q)", kind: "const" }); return fc("_mz", [r, lit(n), args[0], args[1] ?? NIL]); }
            if (kind === "Map" && plainKey(targs[0]) && args.length) {
                const texts1 = base(targs[0]) === "String";
                if (n === "containsKey") return { ...js(18, 2, [r, 18], ".has(", [args[0], 2], ")"), bool: true };
                if (n === "get" && args.length === 1) return orNull(js(18, 2, [r, 18], ".get(", [args[0], 2], ")"));
                if (n === "remove") { own.set("_mr", { name: "_mr", text: "(c,k)=>{let r=c.delete(k);r&&$V(c);return r}", kind: "const" }); return { ...fc("_mr", [r, args[0]]), bool: true }; }
                if (n === "set") return dropped ? fc("_mu", [r, ...args]) : js(1, 3, [fc("_mu", [r, ...args]), 2], ",null");
            }
            if (kind === "List" && (n === "contains" || n === "indexOf") && targs.length === 1 && plainKey(targs[0]) && plainKey(insideAt(1))) return n === "contains" ? { ...js(18, 2, [r, 18], ".includes(", [args[0], 2], ")"), bool: true } : js(18, 2, [r, 18], ".indexOf(", [args[0], 2], ")");
            if (kind) {
                if (kind === "String" && targs.every((x) => x === "String")) { const direct = { contains: "includes", startsWith: "startsWith", endsWith: "endsWith", indexOf: "indexOf", lastIndexOf: "lastIndexOf", split: "split" }[n]; if (direct) return js(18, n === "split" ? 1 : 0, [r, 18], `.${direct}(`, [args[0], 2], ")"); }
                const text = member(R, kind, n, args.length);
                if (text) {
                    const alias = /^\(?o(?:,p)?(?:,q)?\)?=>(\$\w+)\(o(,p)?(,q)?\)$/.exec(text);
                    if (alias && (alias[2] ? 1 : 0) + (alias[3] ? 1 : 0) === args.length) return fc(alias[1], [r, ...args]);
                    const k = `${kind}_${n}_${args.length}`; own.set(k, { name: k, text, kind: "const" }); return fc(k, [r, ...args]);
                }
            }
            if (/^(Element|Document|DocumentFragment|Text)$/.test(b)) { const id = `std.dom.$${b}.${n}`; if (R.has("NATIVE:" + id)) return X.native(id, [r, ...args], [t, ...targs], dropped); }
            return fc(anyOf(n, args.length, false), [r, ...args]);
        },
        property(e, n, t) {
            const b = base(t), is = some(t);
            if (is && n === "length" && (b === "String" || /^List(<|$)/.test(b))) return { ...js(18, b === "String" ? 0 : 2, [e, 18], ".length") };
            const kind = is && (b === "String" ? "String" : /^List(<|$)/.test(b) ? "List" : /^Map(<|$)/.test(b) ? "Map" : null);
            if (kind) { if (n === "length" && kind === "Map") return js(18, 2, [e, 18], ".size"); const text = member(R, kind, n, 0); if (text) { const alias = /^o=>(\$\w+)\(o\)$/.exec(text); if (alias) return fc(alias[1], [e]); const k = `${kind}_${n}_0`; own.set(k, { name: k, text, kind: "const" }); return fc(k, [e]); } }
            if (is && t === "Error" && (n === "code" || n === "message") && !below("Error").length) return js(18, 2, [e, 18], n === "code" ? ".c" : ".m");
            return fc(anyOf(n, 0, true), [e]);
        },
        native(id, args, ts, dropped) {
            if (id === "std.str" && args.length === 1) { const t = ts[0]; if (t === "String") return cutText(args[0]); if (t === "Int" || t === "Bool") return { ...bin("+", lit(""), args[0]), text: true }; if (t === "Float") return fc("$fs", [float(args[0], t)], args[0].c); return fc("$Sh", args, Math.max(2, args[0].c)); }
            if (id === "std.dom.document") return { k: "js", p: 20, c: 0, t: ["document"] };
            if (id === "std.print") { if (args.length === 1 && ts[0] === "String") { const e = call("console.log", [cutText(args[0])]); return dropped ? e : orNull(e); } return fc("_pr", args); }
            const el = (e, t) => (some(t) ? e : fc("$nn", [e]));
            if (id === "std.dom.$Element.setAttribute" && base(ts[0]) === "Element") {
                const ns = textsAt(1), vs = textsAt(0);
                if (ns && ns.every(SAFE) && base(ts[2]) === "String") {
                    for (const x of ns) { if (URLS.test(x.replace(/^.*:/, ""))) attribute.url.add(x); if (/^style$/i.test(x)) attribute.css = true; if (x === "value") attribute.value = true; }
                    own.set("_sa", { name: "_sa", kind: "const", get text() { const u = [...attribute.url]; return `(e,n,v)=>{${u.length ? `(${u.map((x) => `n==${quote(x)}`).join("||")})&&$fl_url(n,v);` : ""}${attribute.css ? 'n=="style"&&$fl_css(v);' : ""}e.getAttribute(n)!==v&&e.setAttribute(n,v);${attribute.value ? 'n=="value"&&"value"in e&&e.value!==v&&(e.value=v)' : ""}}`; } });
                    const e = fc("_sa", [el(args[0], ts[0]), args[1], args[2]]); return dropped ? e : js(1, 3, [e, 2], ",null");
                }
            }
            if (id === "std.dom.$CSSStyleDeclaration.setProperty" && textsAt(1)?.every((x) => /^(--[-A-Za-z0-9_]+|-?[A-Za-z][-A-Za-z0-9]*)$/.test(x) && x.length <= 256) && ts[2] === "String") {
                own.set("_sp", { name: "_sp", kind: "const", text: '(s,p,v)=>{$fl_css(v);(s.getPropertyValue(p)!==v||s.getPropertyPriority(p)!=="")&&s.setProperty(p,v)}' });
                const e = fc("_sp", args); return dropped ? e : js(1, 3, [e, 2], ",null");
            }
            if (id === "std.dom.$Document.createElement" && textsAt(0)?.every((x) => /^[A-Za-z][A-Za-z0-9-]*$/.test(x) && !/^(script|iframe|frame|frameset|object|embed|applet|portal|fencedframe|base|meta|link|noscript|style|title|set|animate|animatemotion|animatetransform|discard|handler|listener)$/i.test(x))) return js(18, 2, [args[0], 18], ".createElement(", [args[1], 2], ")");
            const p = R.get("NATIVE:" + id);
            if (!p) { const k = "_no"; own.set(k, { name: k, text: "n=>$E(\"FLET3301\",`${n} is not in the page written by this frog yet.`)", kind: "const" }); return fc(k, [lit(id)]); }
            const f = /^(?:\(([^)]*)\)|(\w+))=>([^{].*)$/s.exec(p.text), gives = dropped || /^\s*\(?\$nn\(\w+\)\.(\w+)$|===|^\$(fl|fj)\$|\.(get|has|closest|matches|query|create|contains|clone)\w*\(|Math\.round|\?\?/.test(f?.[3] ?? "");
            let e = null;
            if (f) {
                const ps = (f[1] ?? f[2]).split(",").filter(Boolean), body = f[3];
                // Each parameter once, in its place: written where it is called.
                const parts = []; let at = 0, k = 0, ok = ps.length >= args.length && ps.every((x) => !/[=.]/.test(x));
                for (const m of body.matchAll(/[A-Za-z_$][\w$]*/g)) {
                    if (!ok || !ps.includes(m[0]) || body[m.index - 1] === ".") continue;
                    if (ps[k] !== m[0] || k >= args.length) { ok = false; break; }
                    let from = m.index, to = m.index + m[0].length, prec = /[.[(]/.test(body[to] ?? "") ? 18 : /[(,]/.test(body[from - 1] ?? "(") && /[),]/.test(body[to] ?? ")") ? 2 : 16;
                    if (body.slice(from - 4, from) === "$nn(" && body[to] === ")" && some(ts[k])) { from -= 4; to++; prec = /[.[(]/.test(body[to] ?? "") ? 18 : /[(,]/.test(body[from - 1] ?? "(") && /[),]/.test(body[to] ?? ")") ? 2 : 16; }
                    parts.push(body.slice(at, from), [args[k], prec]); at = to; k++;
                }
                if (ok && k === args.length && (k === ps.length || !ps.slice(k).some((x) => new RegExp(`\\b${x}\\b`).test(body))) && !/`/.test(body)) {
                    parts.push(body.slice(at)); const text = parts.filter((x) => typeof x === "string"); text.forEach((x) => { for (const n of names(x)) if (n[0] === "$") used.add(n); });
                    const bare = /^[\w$.]*$|^\$[\w$]+\(.*\)$|^[\w$]*\.?[\w$.]+\(.*\)$/s.test(body) || /^\$nn\(\w+\)[\w$.]*(\(.*\))?$/s.test(body);
                    if (body[0] === "(" && body.endsWith(")") && /^\([^()]*\)?/.test(body) && /=v\)$|=t\)$/.test(body)) { const inner = [parts[0].slice(1), ...parts.slice(1, -1), parts[parts.length - 1].slice(0, -1)]; e = js(2, 3, ...inner.filter((x) => x !== "")); }
                    else e = js(bare ? 18 : 2, /^\w+$/.test(body) ? 0 : 3, ...parts.filter((x) => x !== ""));
                    if (/^\$nn\(\w+\)\.(textContent|id|className|tagName|clientWidth|value)$/.test(body)) e.c = Math.max(2, ...args.map((a) => a.c));
                }
            }
            if (!e) { const k = name(`n:${id}`); own.set(k, { name: k, text: p.text, kind: "const" }); used.add(k); e = call(k, args); }
            return gives ? e : orNull(e);
        },
        // A place kept as a value: read by g(), set by s(x).
        reference(r) {
            if (r.kind === "field") return fc("$or", [r.o, lit(r.i)], 1);
            if (r.kind === "index") { own.set("_xr", { name: "_xr", text: "(c,i)=>({g:()=>_gi(c,i),s:x=>_si(c,i,x)})", kind: "const" }); return fc("_xr", [r.o, r.i], 1); }
            if (r.kind === "prop") { own.set("_xp", { name: "_xp", text: "(o,n)=>({g:()=>o[n],s:x=>o[n]=x})", kind: "const" }); return fc("_xp", [r.o, lit(r.i)], 1); }
            r.v.shared = true; return js(20, 1, "{g:()=>", [read(r.v), 2], ",s:x=>", [{ k: "set", v: r.v, e: { k: "lit", t: "x", c: 0 }, c: 3 }, 2], "}");
        },
        future: () => (used.add("$W"), call("new $W", [])),
        object(i) { classUsed.add(i); used.add("$O"); return call("new $O", [{ k: "lit", t: name(`c${i}`), c: 0 }]); },
        error: (c, m) => fc("$er", [c, m], 2),
        map(l) { if (!l.length) return { k: "js", p: 19, c: 1, t: ["new Map"] }; const plain = l.every((e, i) => i % 2 || (e.k === "lit" && (typeof e.v !== "object" || e.v === null))); return fc(plain ? "_ms" : "_mm", l, 1); },
        index(c, i, tc, ti) { const b = base(tc); return fc(/^List(<|$)/.test(b) ? "_lg" : /^Map(<|$)/.test(b) ? (plainKey(ti) ? (base(ti) === "String" ? "_mt" : "_mi") : "$my") : b === "String" ? "_gs" : "_gi", [c, i]); },
        setIndex(c, i, v, tc, ti) { const b = base(tc); return fc(/^List(<|$)/.test(b) ? "_ls" : /^Map(<|$)/.test(b) && plainKey(ti) ? "_mu" : "_si", [c, i, v]); },
        iterate(what, args, t) { const known = /^(List|Map|ReadList|ReadMap)(<|$)/.test(base(t)); if (some(t) && /^List(<|$)/.test(t) && what !== "value") return fc({ version: "_lv", count: "_lc", item: "_li" }[what], args, what === "version" ? 2 : 3); return fc({ version: known ? "$iv" : "_iv", count: known ? "$ic" : "_ic", item: known ? "$ii" : "_ii", value: /^Map(<|$)/.test(base(t)) ? "$iw" : "_iw" }[what], args, what === "version" ? 2 : 3); },
        result(f, e, t) { if (f.rt === undefined || f.rt < 0 || fits(t, types[f.rt])) return e; asked.add(types[f.rt]); return fc("_rc", [e, lit(types[f.rt]), lit(f.name)]); },
        thrown: (e, t) => (t === "Error" ? (used.add("$Thr"), call("new $Thr", [e])) : fc("_th", [e])),
        dropped: (e) => e,
        // One that captures nothing is one value, however often it is asked for: a function of the module.
        closure(i) { const F = P.funcs[i]; if (!F.caps.length) { funcUsed.add(i); return { k: "lit", t: name(`f${i}`), v: { function: i }, c: 0 }; } if (!F.done) prepare(F); return { k: "fn", F, c: 1, i }; },
        callValue(g, args, t, dropped) { const known = t && base(t).startsWith("fun(") && some(t) && arity(t) === args.length, e = known ? call(g, args) : call(fc("$cv", [g, lit(args.length)]), args); const gives = known && /\)\s*:\s*[^()]*[^?()]$/.test(t) && !/: (Any|Void)$/.test(t); return dropped || gives ? e : orNull(e); },
        variant(a, k, args) { enumUsed.add(a); if (!args.length) { variants.add(`${a}_${k}`); used.add("$ne"); return { k: "lit", t: name(`v${a}_${k}`), c: 0, v: { variant: [a, k] } }; } used.add("$N"); return js(19, 1, `new $N(${name(`e${a}`)},${k},`, [{ k: "arr", a: args, c: Math.max(1, ...args.map((x) => x.c)) }, 2], ")"); },
        isVariant(e, a, k, t) { if (base(t) === M.enums[a][0] && some(t)) return bin("==", js(18, 0, [e, 18], ".k"), lit(k)); enumUsed.add(a); return fc("_ev", [e, { k: "lit", t: name(`e${a}`), c: 0 }, lit(k)], e.c); },
        payload: (e, i, t) => (ENUM.has(base(t)) && some(t) ? js(18, 0, [e, 18], `.v[${i}]`) : fc("$np", [e, lit(i)])),
        record(a, args) { recordUsed.add(a); used.add("$R"); return js(19, 1, `new $R(${name(`r${a}`)},`, [{ k: "arr", a: args, c: Math.max(1, ...args.map((x) => x.c)) }, 2], ")"); },
        copyRecord: (e) => fc("_cr", [e], Math.max(2, e.c)),
        field(e, i, r) { const v = js(18, 0, [e, 18], `.v[${i}]`); return structs ? fc("$sv", [v], Math.max(2, e.c)) : v; },
        update: (r, i, rec, v) => fc("$ru", [r, lit(i), v], Math.max(2, r.c, v.c)),
        collection: (a, s) => fc("_qz", s ? [lit(a - 17), s] : [lit(a - 17)]),
        complete: (w, r) => fc("_cf", [w, r]),
        completed: (v, a) => fc("_cd", a ? [v, lit(a)] : [v]),
    };
    const arity = (t) => { t = base(t); const a = t.slice(4); let d = 0, n = 0, any = false; for (const c of a) { if ("(<".includes(c)) d++; else if (c === ")" && d === 0) break; else if (")>".includes(c)) d--; else if (c === "," && d === 0) n++; if (!/\s/.test(c)) any = true; } return any ? n + 1 : 0; };

    function prepare(f) {
        f.done = true;
        tree(f, X);
        // A parameter's check, where some caller could give something else.
        const checks = [];
        f.pt.forEach((t, p) => { if (t < 0 || sure(f.index, p)) return; const T = types[t], v = f.local(p), a = [read(v)]; asked.add(T); checks.push({ s: "do", e: { k: "set", v, c: 3, e: T === "String" ? fc("_pS", [...a, lit(p + 1), lit(f.name)]) : T === "Int" ? fc("_pI", [...a, lit(p + 1), lit(f.name)]) : fc("_pa", [...a, lit(T), lit(p + 1), lit(f.name)]) } }); });
        f.checks = checks.length;
        f.body = [...checks, ...f.body];
        if (f.void && !exported.includes(f.name)) f.body = quiet(f.body); else f.void = false;
        shorten(f, X);
    }
    // `return null` in a function that has nothing to say: its end alone, or `return`.
    const quiet = (l) => l.flatMap((x) => { for (const k of ["a", "b", "body", "handler"]) if (Array.isArray(x[k])) x[k] = quiet(x[k]); return x.s !== "ret" ? [x] : [...(x.e.c > 0 ? [{ s: "do", e: x.e.k === "seq" && x.e.a[1] === NIL ? x.e.a[0] : x.e }] : []), { s: "ret", e: NIL, top: true }]; });
    // ---- The functions something reaches, from the top.
    prepare(P.top);
    for (const i of [M.app, M.start, ...(M.errors ?? []), ...exported.map((n) => P.funcs.findIndex((f) => f.name === n))]) if (i >= 0) funcUsed.add(i);
    const written = [], seen = new Set();
    for (let again = true; again; ) { again = false; for (const i of [...funcUsed]) if (!seen.has(i)) { seen.add(i); again = true; const F = P.funcs[i]; if (!F.done) prepare(F); written.push(F); } for (const c of classUsed) for (const [n, i] of Object.entries(M.classes[c][3])) if (dynamic.has(n) || ["equals", "hashCode", "toString"].includes(n)) funcUsed.add(i); for (const i of funcUsed) if (!seen.has(i)) again = true; }
    const errors = M.errors ?? [];

    if (on("inline")) inline(P, written, { X, exported, errors: M.errors ?? [] });
    // ---- Declarations, then names. A variable of a closure is any letter its own function and those in it do not use.
    const every = (f, w) => { w(f); const expr = (e) => { if (e.k === "fn") { every(e.F, w); return; } for (const [o, i] of under(e)) expr(o[i]); }; const all = (l) => { for (const x of l) { for (const [o, k] of heads(x)) expr(o[k]); if (x.s === "let") expr(x.e); for (const y of lists(x)) all(y); } }; all(f.body); };
    for (const f of [P.top, ...written]) every(f, (g) => { if (!g.declared) { g.declared = true; if (on("loops")) counters(g); declare(g); } });
    const usesOfText = new Map();
    const sweep = (e) => { if (e.k === "lit" && (typeof e.v === "string" || e.F !== undefined)) usesOfText.set(e.t, (usesOfText.get(e.t) ?? 0) + 1); if (e.k === "fn") return; for (const [o, i] of under(e)) sweep(o[i]); };
    const sweepAll = (l) => { for (const x of l) { for (const [o, k] of heads(x)) sweep(o[k]); if (x.s === "let") sweep(x.e); for (const y of lists(x)) sweepAll(y); } };
    for (const f of [P.top, ...written]) every(f, (g) => sweepAll(g.body));
    const shared = new Map([...usesOfText].filter(([t, n]) => n > 1 && (t.length >= texts || t.startsWith("new "))).map(([t], i) => [t, name(`k${i}`)]));

    const LETTERS = "abcdefghijklmnopqrstuvwxyz", letter = (i) => (i < 26 ? LETTERS[i] : LETTERS[Math.floor(i / 26 - 1) % 26] + "0123456789"[Math.floor((i - 26) / 26 / 26) % 10] + (i >= 26 * 27 ? "x" : "") + LETTERS[i % 26]);
    const naming = (f) => {
        const taken = new Set([...free(f)].map((v) => v.name).filter(Boolean)); let i = 0;
        const next = () => { for (;;) { const n = letter(i++); if (!taken.has(n) && !["do", "if", "in", "of", "as", "is"].includes(n)) return n; } };
        for (let p = 0; p < f.params; p++) f.local(p).name = next();
        const walk = (e) => { if ((e.k === "var" || e.k === "set") && e.v.of === f && !e.v.name) e.v.name = next(); if (e.k === "fn") { for (const v of free(e.F)) if (v.of === f && !v.name) v.name = next(); return; } for (const [o, k] of under(e)) walk(o[k]); };
        const all = (l) => { for (const x of l) { if (x.s === "let" && !x.v.name) x.v.name = next(); if ((x.s === "try" || x.s === "of") && x.v && !x.v.name) x.v.name = next(); if (x.s === "fresh" && x.v.of === f && !x.v.name) x.v.name = next(); for (const [o, k] of heads(x)) walk(o[k]); if (x.s === "let") walk(x.e); for (const y of lists(x)) all(y); } };
        for (const v of f.declare) v.name ??= next();
        all(f.body);
    };
    P.top.vars.forEach((v) => { if (v) v.name = name(`t${v.slot}`); }); P.top.temps.forEach((v) => { v.name = name(`u${v.n}`); });
    globals.forEach((v) => { if (v) v.name = name(`g${v.slot}`); });
    for (const f of written) every(f, naming);
    every(P.top, (g) => { if (g !== P.top) naming(g); });

    // ---- Text
    const cell = (v) => v.fresh && v.boxed;
    const put = (e, min) => { const [t, p] = show(e); return p < min ? `(${t})` : t; };
    const show = (e) => {
        switch (e.k) {
            case "lit": return [shared.get(e.t) ?? e.t, e.t[0] === "-" ? 15 : e.p ?? 20];
            case "var": return [cell(e.v) ? `${e.v.name}.v` : e.v.name, 20];
            case "set": return [`${cell(e.v) ? `${e.v.name}.v` : e.v.name}=${put(e.e, 2)}`, 2];
            case "un": return [`${e.o}${put(e.e, 15)}`, 15];
            case "bin": { const p = PREC[e.o], mix = (x) => (e.o === "??" && x.k === "bin" && (x.o === "||" || x.o === "&&")) || ((e.o === "||" || e.o === "&&") && x.k === "bin" && x.o === "??"); const l = mix(e.l) ? `(${show(e.l)[0]})` : put(e.l, p), r = mix(e.r) ? `(${show(e.r)[0]})` : put(e.r, e.o === "&&" || e.o === "||" ? p : p + 1); return [`${l}${e.o}${e.o === "+" && r[0] === "+" ? " " : ""}${r}`, p]; }
            case "cond": return [`${put(bare(e.q), 4)}?${put(e.a, 2)}:${put(e.b, 2)}`, 3];
            case "call": return [`${typeof e.f === "string" ? e.f : put(e.f, 18)}(${e.a.map((a) => put(a, 2)).join(",")})`, 18];
            case "js": return [e.t.map((x) => (typeof x === "string" ? x : put(x[0], x[1]))).join(""), e.p];
            case "arr": return [`[${e.a.map((a) => put(a, 2)).join(",")}]`, 20];
            case "seq": return [e.a.map((a) => put(a, 2)).join(","), 1];
            case "fn": { const F = e.F; const boxed = [...free(F)].filter(cell); const t = arrow(F); return boxed.length ? [`(${boxed.map((v) => v.name).join(",")}=>${t})(${boxed.map((v) => v.name).join(",")})`.replace(/^\(([^,()]*,[^()]*)=>/, "(($1)=>"), 18] : [t, 2]; }
            default: throw new Error("show " + e.k);
        }
    };
    const bare = (e) => (e.k === "un" && e.o === "!" && e.e.k === "un" && e.e.o === "!" ? e.e.e : e);
    const arrow = (F) => {
        const ps = Array.from({ length: F.params }, (_, p) => F.local(p).name), head = ps.length === 1 ? ps[0] : `(${ps.join(",")})`, boxed = F.vars.filter((v) => v && v.param && cell(v));
        if (!boxed.length && F.body.length === 1 && F.body[0].s === "ret" && !F.declare.length) { const t = put(F.body[0].e, 2); return `${head}=>${t[0] === "{" ? `(${t})` : t}`; }
        if (!boxed.length && F.body.length === 1 && F.body[0].s === "do" && !F.declare.length && !F.closure) { const t = put(F.body[0].e, 2); return `${head}=>${t[0] === "{" ? `(${t})` : t}`; }
        const decl = F.declare.map((v) => (cell(v) ? `${v.name}={v:null}` : v.name));
        return `${head}=>{${boxed.map((v) => `${v.name}={v:${v.name}};`).join("")}${decl.length ? `let ${decl.join(",")};` : ""}${tidy(block(F.body, null))}}`;
    };
    const tidy = (t) => t.replace(/;$/, "");
    /** A list of statements. `loop`: the innermost loop around it, whose exits need no label. */
    const block = (l, loop) => {
        let out = "";
        for (let i = 0; i < l.length; i++) {
            const x = l[i];
            if (x.s === "let") { const all = [x]; while (l[i + 1]?.s === "let") all.push(l[++i]); const nextLoop = l[i + 1]; const t = `let ${all.map((y) => `${y.v.name}=${cell(y.v) ? `{v:${put(y.e, 2)}}` : put(y.e, 2)}`).join(",")}`; if (nextLoop?.s === "loop") { out += loopText(nextLoop, t, l.slice(i + 2).some((y) => mentions(y, all))); i++; continue; } out += t + ";"; continue; }
            if (x.s === "do") { const all = [x]; while (l[i + 1]?.s === "do") all.push(l[++i]); const t = all.map((y) => alone(put(y.e, 2))).join(";"); if (l[i + 1]?.s === "loop") { out += loopText(l[++i], all.map((y) => put(y.e, 2)).join(","), false); continue; } out += t + ";"; continue; }
            out += one(x, loop);
        }
        return out;
    };
    const mentions = (x, vs) => { let r = false; const e = (y) => { if ((y.k === "var" || y.k === "set") && vs.some((z) => z.v === y.v)) r = true; if (y.k === "fn") { for (const v of free(y.F)) if (vs.some((z) => z.v === v)) r = true; return; } for (const [o, i] of under(y)) e(o[i]); }; const s = (y) => { for (const [o, k] of heads(y)) e(o[k]); if (y.s === "let") e(y.e); lists(y).forEach((l) => l.forEach(s)); }; s(x); return r; };
    const loopText = (x, init, keep) => {
        const label = needsLabel(x.body, x.l, true) ? `${lab(x.l)}:` : "", start = keep ? init + ";" : "", inn = keep ? "" : init;
        const body = block(x.body, x.l), one1 = x.body.length === 1 && x.body[0].s !== "let";
        return `${start}${label}for(${inn};${x.q ? put(bare(x.q), 1) : ""};${(x.u ?? []).map((u) => put(u, 2)).join(",")})${x.body.length === 0 ? "{}" : one1 ? body : `{${tidy(body)}}`}`;
    };
    const alone = (t) => (/^(\{|function\b|class\b)/.test(t) ? `(${t})` : t); // an expression that is a statement
    const lab = (l) => `L${l.id}`;
    // Whether an exit or a next turn of loop `l` stands inside another loop.
    const needsLabel = (list, l, outer) => list.some((x) => ((x.s === "exit" || x.s === "next") && x.l === l && !outer) || lists(x).some((y) => needsLabel(y, l, outer && x.s !== "loop" && x.s !== "of")));
    const arm = (l, loop) => { // one statement, or several in braces
        if (l.every((x) => x.s === "do") && l.length) return alone(l.map((x) => put(x.e, 2)).join(",")) + ";";
        const t = block(l, loop);
        return l.length === 1 && l[0].s !== "let" ? t : `{${tidy(t)}}`;
    };
    // Whether the text of a statement ends with an `if` that would take an `else` written after it.
    const open = (x) => (x.s === "if" ? !x.b.length || (x.b.length === 1 && open(x.b[0])) : (x.s === "loop" || x.s === "of") && x.body.length === 1 && open(x.body[0]));
    const one = (x, loop) => {
        switch (x.s) {
            case "if": {
                if (!x.b.length && x.a.length === 1 && x.a[0].s === "do") { const q = bare(x.q); return alone(put(q.k === "un" && q.o === "!" ? { ...bin("||", bare(q.e), x.a[0].e), c: 3 } : { ...bin("&&", q, x.a[0].e), c: 3 }, 2)) + ";"; }
                const a = arm(x.a, loop), b = x.b.length ? arm(x.b, loop) : "", dangling = x.b.length && x.a.length === 1 && open(x.a[0]);
                return `if(${put(bare(x.q), 1)})${dangling ? `{${tidy(a)}}` : a}${b && `else${b[0] === "{" ? "" : " "}${b}`}`;
            }
            case "loop": return loopText(x, "", false);
            case "of": { const label = needsLabel(x.body, x.l, true) ? `${lab(x.l)}:` : "", body = block(x.body, x.l), q = put(x.q, 2); return `${label}for(let ${x.v.name} of ${q})${x.body.length === 1 && x.body[0].s !== "let" ? body : `{${tidy(body)}}`}`; }
            case "block": return `${lab(x.l)}:{${tidy(block(x.body, loop))}}`;
            case "leave": return `break ${lab(x.l)};`;
            case "exit": return x.l === loop ? "break;" : `break ${lab(x.l)};`;
            case "next": return x.l === loop ? "continue;" : `continue ${lab(x.l)};`;
            case "ret": { if (x.top) return "return;"; const t = put(x.e, 1); return `return${/^[\w$]/.test(t) ? " " : ""}${t};`; }
            case "throw": return `throw ${put(x.e, 1)};`;
            case "rethrow": return "throw E;";
            case "try": { const n = x.v.name, all = x.type === "Any" || x.type === "Any?"; used.add("$te"); if (!all) used.add("_ca"); return `try{${tidy(block(x.body, loop))}}catch(E){${all ? "" : `if(!_ca($te(E),${quote(x.type)}))throw E;`}let ${n}=$te(E);${tidy(block(x.handler, loop))}}`; }
            case "fresh": return `${x.v.name}={v:${x.v.name}.v};`;
            default: throw new Error("one " + x.s);
        }
    };
    const functions = written.map((f) => [f, arrow(f)]);
    // An end of the top code that stands inside a loop leaves a function: a module has no `return`.
    const leaves = (l) => l.some((x) => x.s === "ret" || lists(x).some(leaves)), inside = leaves(P.top.body), topText = inside ? `(()=>{${tidy(block(P.top.body, null))}})();` : block(P.top.body, null);

    // ---- The runtime by use, and everything's name.
    const classText = [...classUsed].map((i) => { const c = M.classes[i], ms = Object.entries(c[3]).filter(([n]) => dynamic.has(n) || ["equals", "hashCode", "toString"].includes(n)); const fields = c[2].map((d) => (d[2] === 1 ? "[]" : d[2] === 2 ? "new Map" : d[2] > 2 ? (used.add("$qz"), `$qz(${d[2] - 3})`) : d[1] === null || typeof d[1] !== "object" ? (typeof d[1] === "string" ? quote(d[1]) : String(d[1])) : d[1].F !== undefined ? (used.add("$F"), `new $F(${Number(d[1].F)})`) : d[1].I !== undefined ? `${d[1].I}n` : (used.add("$Y"), `new $Y(${d[1].L},${quote(d[1].U)})`))); return [`c${i}`, `{n:${quote(c[0])},a:${JSON.stringify(c[1])}${anyMember ? `,fn:${JSON.stringify(c[2].map((d) => d[0]))}` : ",fn:[]"},s:${c[4]},m:{__proto__:null${ms.length ? "," : ""}${ms.map(([n, f]) => `${/^[A-Za-z_$][\w$]*$/.test(n) ? n : quote(n)}:${name(`f${f}`)}`).join(",")}},f:()=>[${fields.join(",")}]}`]; });
    if (M.start >= 0 || M.app >= 0) used.add("$fl$append");
    used.add("_fail"); if (!M.classes.some((c) => c[1].includes("Error") || c[0] === "Error")) own.set("_fail", { name: "_fail", text: 'x=>{console.error("froglet: "+$msg($te(x)));throw x}', kind: "const" });
    // Those that runtime.error asked for are told of the error that ends the program, until one fails itself.
    if (errors.length) own.set("_fail", { ...own.get("_fail"), text: own.get("_fail").text.replace("{", () => `{try{for(const h of [${errors.map((i) => name(`f${i}`)).join(",")}])h($te(x))}catch{}`) });
    used.add("$pf");
    own.set("$is", { name: "$is", text: "(v,t)=>_T[t](v)", kind: "const" });
    own.set("_T", { name: "_T", text: `{${[...asked].map((t) => `${/^[A-Za-z_$][\w$]*$/.test(t) ? t : quote(t)}:v=>${test(t)}`).join(",")}}`, kind: "const" });
    if (![...asked].some((t) => /^Float/.test(t))) for (const n of ["_ck", "_pa", "_rc"]) own.set(n, { ...own.get(n), text: own.get(n).text.replace("$fa(v,t)", "v") });
    if ([...asked].some((t) => test(t).includes("_isAny"))) { const p = R.get("$is"); own.set("_isAny", { ...p, name: "_isAny", text: p.text.replace(/\$is\(/g, "_isAny(") }); }
    const pieces = link(R, used, own);
    const needsTypes = pieces.some((p) => p.name === "TYPES");
    const runtime = [];
    for (const p of pieces) { if (p.kind === "class") runtime.push(p.text); else if (runtime.length && runtime[runtime.length - 1].startsWith("let ")) runtime[runtime.length - 1] += `,${p.name}=${p.text}`; else runtime.push(`let ${p.name}=${p.text}`); }
    const ed = [...enumUsed].map((i) => [`e${i}`, `{n:${quote(M.enums[i][0])},k:${JSON.stringify(M.enums[i][1])}}`]);
    const vs = [...variants].map((v) => [`v${v}`, `$ne(${name(`e${v.split("_")[0]}`)},${v.split("_")[1]})`]);
    const rd = [...recordUsed].map((i) => { const r = M.records[i]; return [`r${i}`, `{n:${quote(r[0])}${anyMember ? `,f:${JSON.stringify(r[1])}` : ",f:[]"},k:${quote(r[3])}}`]; });
    const defs = [...ed, ...vs, ...rd, ...functions.map(([f, t]) => [`f${f.index}`, t]), ...classText];
    const module = [...[...globals.filter(Boolean), ...P.top.declare].map((v) => (cell(v) ? `${v.name}={v:null}` : v.name)), ...[...shared].map(([t, n]) => `${n}=${t}`), ...defs.map(([n, t]) => `${name(n)}=${t}`)];
    const result = pieces.some((p) => p.name === "RESULT") ? M.enums.findIndex((e) => e[0] === "Result") : -1;
    const start = M.start >= 0 ? `${name(`f${M.start}`)}()` : M.app >= 0 ? `$fl$append(document.body,${name(`f${M.app}`)}())` : "";
    let text = [
        ...runtime.map((x) => (x.startsWith("class") ? x : x + ";")),
        module.length ? `let ${module.join(",")};` : "",
        result >= 0 && enumUsed.has(result) ? `RESULT=${name(`e${result}`)};` : "",
        needsTypes ? `TYPES=new Set(${JSON.stringify([...new Set([...M.classes.flatMap((c) => [c[0], ...c[1]]), ...M.enums.map((e) => e[0])])])});` : "",
        'if(typeof document!="undefined"){let r=document.documentElement;r.setAttribute("data-platform","web");r.setAttribute("data-form-factor",$pf())}',
        `try{${topText}${start}}catch(x){_fail(x)}`.replace(/;\}catch/, "}catch"),
        exported.length ? `const calls={${exported.map((n) => `${quote(n)}:${name(`f${P.funcs.findIndex((f) => f.name === n)}`)}`).join(",")}};export const call=(n,...a)=>calls[n]?.(...a);` : "",
    ].join("");
    if (!on("tree")) return { ...short(text, new Set(pieces.map((p) => p.name))), pieces, functions: functions.length };
    if (process.env.RAW) writeFileSync(process.env.RAW, text);
    const got = reach(parse(text)), ast = squeeze(got.ast), top = new Set(ast.body.flatMap((s) => (s.type === "ClassDeclaration" ? [s.id.name] : s.type === "VariableDeclaration" ? s.declarations.map((d) => d.id.name) : [])));
    return { ...short(print(ast), top), pieces, functions: functions.length, kinds: got.kinds };
}

/** `$mem` without its members of String, List, Map and numbers: those are asked first, name by name. */
function restOf(t) {
    const cutAt = (open, close, by) => { const i = t.indexOf(open), j = t.indexOf(close, i); if (i < 0 || j < 0) throw new Error("$mem is not written as it was: " + open); t = t.slice(0, i) + by + t.slice(j); };
    cutAt('if(typeof o=="string")switch(n){', "else if(Array.isArray(o))switch", 'if(typeof o=="string");');
    cutAt("else if(Array.isArray(o))switch(n){", "else if(o instanceof Map)", "else if(Array.isArray(o));");
    cutAt('else if(o instanceof Map)switch($ko(a[0])?"":n){', "else if(o instanceof $F||", "else if(o instanceof Map);");
    cutAt("else if(o instanceof $F||$I(o))switch(n){", "else if(o instanceof $R)", "else if(o instanceof $F||$I(o));");
    return t;
}

/** Every name of the module and of the runtime in one or two letters, the most used first. */
function short(text, top) {
    const count = new Map(), others = new Set(), mine = (w) => w.startsWith("$$") || top.has(w);
    rename(text, (w) => { if (mine(w)) count.set(w, (count.get(w) ?? 0) + 1); else others.add(w); return w; });
    const FIRST = "ABCDEFGHIJKLMNOPQRSTUVWXYZ_$", REST = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_$";
    const pool = function* () { yield* FIRST; for (const a of FIRST) for (const b of REST) yield a + b; for (const a of FIRST) for (const b of REST) for (const c of REST) yield a + b + c; }(), to = new Map();
    for (const [k] of [...count].sort((x, y) => y[1] - x[1])) { let n; do n = pool.next().value; while (others.has(n)); to.set(k, n); }
    return { text: rename(text, (w) => to.get(w) ?? w), long: text, names: to };
}
