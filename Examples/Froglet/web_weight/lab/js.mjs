// js.mjs: a built module as JavaScript written for its size (a prototype). The instructions become nested code (tree.mjs),
// that code its short form (shorten.mjs), and the runtime is taken by use (link.mjs).
//
//   import { emit } from "./js.mjs"; emit(P, runtimePieces, {call: [names] or null}) -> {text, parts}
//
// What is kept, because a program can show it: the checks whose type is not known when the page is built, the errors with their
// codes and their words, Ints past 2^53, Floats apart from Ints, the version of a collection while a loop goes through it.
import { bin, call, isBool, js, lit, NIL, not, read, tree, under } from "./tree.mjs";
import { count, declare, free, heads, lists, shorten } from "./shorten.mjs";
import { link, member, names, rename } from "./link.mjs";
import { passes } from "./types.mjs";

const quote = (s) => JSON.stringify(s).replace(/\u2028/g, "\\u2028").replace(/\u2029/g, "\\u2029");
const name = (k) => "$$" + k.replace(/\W/g, "_"); // something of the module: its letters are chosen at the end
const PREC = { "??": 4, "||": 4, "&&": 5, "==": 9, "!=": 9, "===": 9, "!==": 9, "<": 10, "<=": 10, ">": 10, ">=": 10, "+": 12 };
const base = (t) => (t ?? "").replace(/\?$/, "");
const some = (t) => typeof t === "string" && !t.endsWith("?") && t !== "Null"; // known, and never null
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

export function emit(P, R, { exported = [], texts = 12 } = {}) {
    const { M } = P, K = M.consts, types = M.types ?? [], used = new Set(), own = new Map(Object.entries(OWN).map(([n, t]) => [n, { name: n, text: t, kind: "const" }]));
    const use = (n) => (used.add(n), n), fc = (n, a, c = 3) => call(use(n), a, c);
    const CLASS = new Map(M.classes.map((c, i) => [c[0], i])), ENUM = new Map(M.enums.map((e, i) => [e[0], i])), RECORD = new Map(M.records.map((r, i) => [r[3], i]));
    const structs = M.classes.some((c) => c[4]), kinds = new Map(); // which classes a value of a type may be
    const below = (t) => { if (!kinds.has(t)) kinds.set(t, M.classes.flatMap((c, i) => (c[0] === t || c[1].includes(t) ? [i] : []))); return kinds.get(t); };
    const dynamic = new Set(), classUsed = new Set(), enumUsed = new Set(), recordUsed = new Set(), variants = new Set(), funcUsed = new Set();
    let anyMember = false;
    const globals = []; const global = (i) => (globals[i] ??= { global: true, slot: i, shared: true, of: null });
    const plainEnum = (t) => ENUM.has(t) && M.enums[ENUM.get(t)][2].every((n) => n === 0);
    const kept = (t) => { t = base(t); if (["String", "Bool", "Null", "Element", "Text", "Document", "Window", "DocumentFragment", "Event"].includes(t) || t.startsWith("fun(") || plainEnum(t)) return true; const c = below(t); return c.length > 0 && c.every((i) => !M.classes[i][4] && M.classes[i][3].equals === undefined); };
    const float = (e, t) => (e.k === "lit" && e.F !== undefined ? { k: "lit", t: String(e.F), v: e.F, c: 0 } : base(t) === "Float" ? js(18, 2, [e, 18], ".f") : e);
    const maybeStruct = (t) => { if (!structs) return false; if (t === null || t === undefined) return true; const b = base(t), c = below(b); return b === "Any" || c.some((i) => M.classes[i][4]); };
    // What a function is given and gives, where the caller does not know it: who calls it.
    const called = new Map(), loose = new Set([...exported.map((n) => P.funcs.findIndex((f) => f.name === n)), M.app, M.start, ...(M.errors ?? []), ...M.classes.flatMap((c) => Object.values(c[3]))]);
    for (const f of [P.top, ...P.funcs]) f.code.forEach((x, i) => { if (x.o === "CallFlet") { const s = f.IN[i]?.s; if (s) (called.get(x.a) ?? called.set(x.a, []).get(x.a)).push(s.slice(s.length - x.b)); } if (x.o === "MakeClosure") loose.add(x.a); });
    const sure = (i, p) => !loose.has(i) && (called.get(i) ?? []).every((s) => passes(s[p], types[P.funcs[i].pt[p]]));

    // A text that shows is cut like every value that shows, at 16384 characters.
    const cutText = (e) => (e.k === "lit" ? e : fc("_ss", [e], e.c));
    const X = {
        P, global, run: fc,
        constant(k) { const v = K[k]; if (v === null || typeof v !== "object") return lit(v); if (v.F !== undefined) { used.add("$F"); return { k: "lit", t: `new $F(${Number(v.F) === Infinity ? "Infinity" : Object.is(Number(v.F), -0) ? "-0" : Number(v.F)})`, v: { F: v.F }, F: Number(v.F), c: 0, p: 19 }; } if (v.I !== undefined) return { k: "lit", t: `${v.I}n`, v: BigInt(v.I), c: 0 }; used.add("$Y"); return { k: "lit", t: `new $Y(${v.L},${quote(v.U)})`, v, c: 0, p: 19 }; },
        truth(e, t) { const b = base(t); if (["String", "Int", "Element", "Event", "Text", "Document", "Window"].includes(b) || b.startsWith("fun(") || below(b).length || RECORD.has(b) || ENUM.has(b)) return { k: "un", o: "!", bool: true, c: e.c, e: { k: "un", o: "!", bool: true, e, c: e.c } }; return { ...fc("$tb", [e], Math.max(2, e.c)), bool: true }; },
        check(e, want, have) {
            if (want === "Any") return e;
            if (want === "Float" && e.k === "lit" && typeof e.v === "number") { used.add("$F"); return { k: "lit", t: `new $F(${e.t})`, v: { F: String(e.v) }, F: e.v, c: 0, p: 19 }; }
            if (want === "Float" && have === "Int") { used.add("$F"); return js(19, 0, "new $F(", [e, 2], ")"); }
            if (have === want + "?") return fc("_kn", [e, lit(want)]);
            const one = { String: "_kS", Int: "_kI", Bool: "_kB", Float: "_kF" }[want];
            if (one) return fc(one, [e]);
            if (want.startsWith("fun(")) return fc("_kf", [e, lit(want)]);
            if (/^List(<|$)/.test(want) && !want.endsWith("?")) return fc("_kl", [e, lit(want)]);
            return fc("_ck", [e, lit(want)]);
        },
        cast: (e, want) => fc("_co", [e, lit(want)]),
        is(e, t, have) {
            if (t === "String") return js(9, 0, "typeof ", [e, 15], '=="string"');
            if (t === "Bool") return js(9, 0, "typeof ", [e, 15], '=="boolean"');
            if (t === "Int") return fc("$I", [e], e.c);
            if (have === t + "?") return bin("!=", e, NIL);
            if (/^List(<|$)/.test(t)) return call("Array.isArray", [e], e.c);
            return fc("$is", [e, lit(t)], Math.max(e.c, 2));
        },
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
        callFunction(i, args) { funcUsed.add(i); const f = P.funcs[i], e = call(name(`f${i}`), args); if (f.pure) e.c = Math.max(...args.map((a) => a.c), f.pure); return e; },
        method(r, n, args, t, targs, dropped) {
            const b = base(t), is = some(t);
            if (is && below(b).length) {
                const all = new Set(below(b).map((i) => M.classes[i][3][n]));
                if (all.size === 1 && !all.has(undefined)) { const [i] = all; funcUsed.add(i); return call(name(`f${i}`), [r, ...args]); }
                dynamic.add(n); return fc("_cm", [r, lit(n), ...args]);
            }
            const kind = is && (b === "String" ? "String" : /^List(<|$)/.test(b) ? "List" : /^Map</.test(b) && targs.length && ["String", "Int", "Bool"].includes(base(/^Map<([^,]*),/.exec(b)?.[1])) ? "Map" : /^Map</.test(b) && !targs.length ? "Map" : null);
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
            anyMember = true; dynamic.add(n);
            return fc("$mem", [r, lit(n), { k: "arr", a: args, c: Math.max(1, ...args.map((a) => a.c)) }, lit(false)]);
        },
        property(e, n, t) {
            const b = base(t), is = some(t);
            if (is && n === "length" && (b === "String" || /^List(<|$)/.test(b))) return { ...js(18, b === "String" ? 0 : 2, [e, 18], ".length") };
            const kind = is && (b === "String" ? "String" : /^List(<|$)/.test(b) ? "List" : /^Map</.test(b) ? "Map" : null);
            if (kind) { if (n === "length" && kind === "Map") return js(18, 2, [e, 18], ".size"); const text = member(R, kind, n, 0); if (text) { const alias = /^o=>(\$\w+)\(o\)$/.exec(text); if (alias) return fc(alias[1], [e]); const k = `${kind}_${n}_0`; own.set(k, { name: k, text, kind: "const" }); return fc(k, [e]); } }
            if (is && t === "Error" && (n === "code" || n === "message") && !below("Error").length) return js(18, 2, [e, 18], n === "code" ? ".c" : ".m");
            anyMember = true; dynamic.add(n);
            return fc("$mem", [e, lit(n), { k: "arr", a: [], c: 1 }, lit(true)]);
        },
        native(id, args, ts, dropped) {
            if (id === "std.str" && args.length === 1) { const t = ts[0]; if (t === "String") return cutText(args[0]); if (t === "Int" || t === "Bool") return { ...bin("+", lit(""), args[0]), text: true }; if (t === "Float") return fc("$fs", [float(args[0], t)], args[0].c); return fc("$Sh", args, Math.max(2, args[0].c)); }
            if (id === "std.print") { if (args.length === 1 && ts[0] === "String") { const e = call("console.log", [cutText(args[0])]); return dropped ? e : js(4, 3, [e, 4], "??null"); } return fc("_pr", args); }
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
            return gives ? e : js(4, 3, [e, 5], "??null");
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
        index(c, i, tc, ti) { const b = base(tc); return fc(/^List(<|$)/.test(b) ? "$gi" : /^Map</.test(b) ? "$my" : b === "String" ? "_gs" : "_gi", [c, i]); },
        setIndex(c, i, v, tc) { return fc(/^List(<|$)/.test(base(tc)) || (/^Map<(String|Int|Bool),/.test(base(tc))) ? "$si" : "_si", [c, i, v]); },
        iterate(what, args, t) { const known = /^(List|Map|ReadList|ReadMap)(<|$)/.test(base(t)); return fc({ version: known ? "$iv" : "_iv", count: known ? "$ic" : "_ic", item: known ? "$ii" : "_ii", value: known ? "$iw" : "_iw" }[what], args, what === "version" ? 2 : 3); },
        result(f, e, t) { if (f.rt === undefined || f.rt < 0 || passes(t, types[f.rt])) return e; return fc("_rc", [e, lit(types[f.rt]), lit(f.name)]); },
        thrown: (e, t) => (t === "Error" ? (used.add("$Thr"), call("new $Thr", [e])) : fc("_th", [e])),
        dropped: (e) => e,
        // One that captures nothing is one value, however often it is asked for: a function of the module.
        closure(i) { const F = P.funcs[i]; if (!F.caps.length) { funcUsed.add(i); return { k: "lit", t: name(`f${i}`), v: { function: i }, c: 0 }; } if (!F.done) prepare(F); return { k: "fn", F, c: 1, i }; },
        callValue(g, args, t, dropped) { const known = t && base(t).startsWith("fun(") && some(t) && arity(t) === args.length, e = known ? call(g, args) : call(fc("$cv", [g, lit(args.length)]), args); const gives = known && /\)\s*:\s*[^()]*[^?()]$/.test(t) && !/: (Any|Void)$/.test(t); return dropped || gives ? e : js(4, 3, [e, 5], "??null"); },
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
        f.pt.forEach((t, p) => { if (t < 0 || sure(f.index, p)) return; const T = types[t], v = f.local(p), a = [read(v)]; checks.push({ s: "do", e: { k: "set", v, c: 3, e: T === "String" ? fc("_pS", [...a, lit(p + 1), lit(f.name)]) : T === "Int" ? fc("_pI", [...a, lit(p + 1), lit(f.name)]) : fc("_pa", [...a, lit(T), lit(p + 1), lit(f.name)]) } }); });
        f.checks = checks.length;
        f.body = [...checks, ...f.body];
        shorten(f);
    }
    // ---- The functions something reaches, from the top.
    prepare(P.top);
    for (const i of [M.app, M.start, ...(M.errors ?? []), ...exported.map((n) => P.funcs.findIndex((f) => f.name === n))]) if (i >= 0) funcUsed.add(i);
    const written = [], seen = new Set();
    for (let again = true; again; ) { again = false; for (const i of [...funcUsed]) if (!seen.has(i)) { seen.add(i); again = true; const F = P.funcs[i]; if (!F.done) prepare(F); written.push(F); } for (const c of classUsed) for (const [n, i] of Object.entries(M.classes[c][3])) if (dynamic.has(n) || ["equals", "hashCode", "toString"].includes(n)) funcUsed.add(i); for (const i of funcUsed) if (!seen.has(i)) again = true; }
    const errors = M.errors ?? [];

    // ---- Declarations, then names. A variable of a closure is any letter its own function and those in it do not use.
    const every = (f, w) => { w(f); const expr = (e) => { if (e.k === "fn") { every(e.F, w); return; } for (const [o, i] of under(e)) expr(o[i]); }; const all = (l) => { for (const x of l) { for (const [o, k] of heads(x)) expr(o[k]); if (x.s === "let") expr(x.e); for (const y of lists(x)) all(y); } }; all(f.body); };
    for (const f of [P.top, ...written]) every(f, (g) => { if (!g.declared) { g.declared = true; declare(g); } });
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
        const all = (l) => { for (const x of l) { if (x.s === "let" && !x.v.name) x.v.name = next(); if (x.s === "try" && x.v && !x.v.name) x.v.name = next(); if (x.s === "fresh" && x.v.of === f && !x.v.name) x.v.name = next(); for (const [o, k] of heads(x)) walk(o[k]); if (x.s === "let") walk(x.e); for (const y of lists(x)) all(y); } };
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
            if (x.s === "do") { const all = [x]; while (l[i + 1]?.s === "do") all.push(l[++i]); const t = all.map((y) => put(y.e, 2)).join(";"); if (l[i + 1]?.s === "loop") { out += loopText(l[++i], all.map((y) => put(y.e, 2)).join(","), false); continue; } out += t + ";"; continue; }
            out += one(x, loop);
        }
        return out;
    };
    const mentions = (x, vs) => { let r = false; const e = (y) => { if ((y.k === "var" || y.k === "set") && vs.some((z) => z.v === y.v)) r = true; if (y.k === "fn") { for (const v of free(y.F)) if (vs.some((z) => z.v === v)) r = true; return; } for (const [o, i] of under(y)) e(o[i]); }; const s = (y) => { for (const [o, k] of heads(y)) e(o[k]); if (y.s === "let") e(y.e); lists(y).forEach((l) => l.forEach(s)); }; s(x); return r; };
    const loopText = (x, init, keep) => {
        const label = needsLabel(x.body, x.l, true) ? `${lab(x.l)}:` : "", start = keep ? init + ";" : "", inn = keep ? "" : init;
        const body = block(x.body, x.l), one1 = x.body.length === 1 && x.body[0].s !== "let";
        return `${start}${label}for(${inn};${x.q ? put(bare(x.q), 1) : ""};${(x.u ?? []).map((u) => put(u, 2)).join(",")})${x.body.length === 0 ? ";" : one1 ? body : `{${tidy(body)}}`}`;
    };
    const lab = (l) => `L${l.id}`;
    // Whether an exit or a next turn of loop `l` stands inside another loop.
    const needsLabel = (list, l, outer) => list.some((x) => ((x.s === "exit" || x.s === "next") && x.l === l && !outer) || lists(x).some((y) => needsLabel(y, l, outer && x.s !== "loop")));
    const arm = (l, loop) => { // one statement, or several in braces
        if (l.every((x) => x.s === "do") && l.length) return l.map((x) => put(x.e, 2)).join(",") + ";";
        const t = block(l, loop);
        return l.length === 1 && l[0].s !== "let" ? t : `{${tidy(t)}}`;
    };
    const one = (x, loop) => {
        switch (x.s) {
            case "if": {
                if (!x.b.length && x.a.length === 1 && x.a[0].s === "do") { const q = bare(x.q); return q.k === "un" && q.o === "!" ? `${put(bare(q.e), 4)}||${put(x.a[0].e, 5)};` : `${put(q, 5)}&&${put(x.a[0].e, 6)};`; }
                const a = arm(x.a, loop), dangling = x.b.length && x.a.length === 1 && x.a[0].s === "if" && !x.a[0].b.length;
                return `if(${put(bare(x.q), 1)})${dangling ? `{${tidy(a)}}` : a}${x.b.length ? `else${/^\{/.test(arm(x.b, loop)) ? "" : " "}${arm(x.b, loop)}` : ""}`;
            }
            case "loop": return loopText(x, "", false);
            case "block": return `${lab(x.l)}:{${tidy(block(x.body, loop))}}`;
            case "leave": return `break ${lab(x.l)};`;
            case "exit": return x.l === loop ? "break;" : `break ${lab(x.l)};`;
            case "next": return x.l === loop ? "continue;" : `continue ${lab(x.l)};`;
            case "ret": { const t = put(x.e, 1); return `return${/^[\w$]/.test(t) ? " " : ""}${t};`; }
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
    const pieces = link(R, used, own);
    if (anyMember) { const p = pieces.find((x) => x.name === "$mem"); if (p) p.text = onlyMembers(p.text, dynamic); }
    const needsTypes = pieces.some((p) => p.name === "$is");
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
    return { ...short(text, pieces), pieces, functions: functions.length };
}

/** `$mem` with only the members some call could mean. */
function onlyMembers(t, wanted) {
    return t; // as it is: PageShake's own cut of the same text is what this would do
}

/** Every name of the module and of the runtime in one or two letters, the most used first. */
function short(text, pieces) {
    const count = new Map(), top = new Set(pieces.map((p) => p.name)), others = new Set(), mine = (w) => w.startsWith("$$") || top.has(w);
    rename(text, (w) => { if (mine(w)) count.set(w, (count.get(w) ?? 0) + 1); else others.add(w); return w; });
    const FIRST = "ABCDEFGHIJKLMNOPQRSTUVWXYZ_$", REST = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_$";
    const pool = function* () { yield* FIRST; for (const a of FIRST) for (const b of REST) yield a + b; for (const a of FIRST) for (const b of REST) for (const c of REST) yield a + b + c; }(), to = new Map();
    for (const [k] of [...count].sort((x, y) => y[1] - x[1])) { let n; do n = pool.next().value; while (others.has(n)); to.set(k, n); }
    return { text: rename(text, (w) => to.get(w) ?? w), long: text, names: to };
}
