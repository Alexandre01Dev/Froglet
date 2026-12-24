// link.mjs: the page's runtime (Froglet.Js/Web/froglet-lib.js and Tools/FrogCliSelfHost/web/froglet-vm.js, joined) as pieces,
// each with what it needs, so that a page takes only what something in it names: a helper, one native, one member of a kind
// of value, one function of the page helpers ($fl) or of JSON ($fj). A prototype: the real thing would hold them apart.
import { readFileSync } from "node:fs";

/** The places of a JavaScript text that are code: 1, or 0 inside a string, a regular expression or a template's text. */
export function codeOf(t) {
    const code = new Uint8Array(t.length), stack = [];
    let before = "";
    for (let i = 0; i < t.length; i++) {
        const c = t[i];
        if (stack.length && stack[stack.length - 1] === "`") { // in a template's text
            if (c === "\\") { i++; continue; }
            if (c === "`") { stack.pop(); before = "`"; continue; }
            if (c === "$" && t[i + 1] === "{") { stack.push("{"); i++; before = "{"; }
            continue;
        }
        if (c === '"' || c === "'") { const from = i; for (i++; t[i] !== c; i++) { if (i >= t.length) throw new Error("a text that never ends: " + t.slice(from, from + 80)); if (t[i] === "\\") i++; } before = '"'; continue; }
        if (c === "`") { stack.push("`"); continue; }
        if (c === "/" && (/[(,=:[!&|?{};+\-*%<>~^]/.test(before) || before === "" || /(^|[^\w$.])(return|typeof|case|in|of)$/.test(t.slice(Math.max(0, i - 8), i).trimEnd()))) {
            let set = false;
            const from = i;
            for (i++; t[i] !== "/" || set; i++) { if (i >= t.length) throw new Error("a regular expression that never ends: " + t.slice(Math.max(0, from - 60), from + 60)); if (t[i] === "\\") i++; else if (t[i] === "[") set = true; else if (t[i] === "]") set = false; }
            while (/[a-z]/.test(t[i + 1] ?? "")) i++;
            before = "/x"; continue;
        }
        if (c === "{") stack.push("{");
        if (c === "}") { const was = stack.pop(); if (stack.length && stack[stack.length - 1] === "`" && was === "{") { before = "}"; continue; } }
        code[i] = 1;
        if (!/\s/.test(c)) before = c;
    }
    return code;
}
/** Cuts at `sep` where nothing is open. */
export function cut(t, sep) {
    const code = codeOf(t), out = [];
    let d = 0, from = 0;
    for (let i = 0; i < t.length; i++) {
        if (!code[i]) continue;
        const c = t[i];
        if ("([{".includes(c)) d++; else if (")]}".includes(c)) d--;
        else if (c === sep && d === 0) { out.push(t.slice(from, i)); from = i + 1; }
    }
    out.push(t.slice(from));
    return out;
}
const IDENT = /[A-Za-z_$][\w$]*/g;
/** Replaces identifiers (not the names of properties, not keys) by f(name). */
export function rename(t, f) {
    const code = codeOf(t);
    return t.replace(IDENT, (w, i) => {
        if (!code[i] || /[\w$]/.test(t[i - 1] ?? "")) return w;
        if (t[i - 1] === "." && t[i - 2] !== ".") return w;
        if (t[i + w.length] === ":" && /[{,]\s*$/.test(t.slice(Math.max(0, i - 3), i)) ) { if (/\{\s*$/.test(t.slice(Math.max(0, i - 3), i)) || !insideTernary(t, i, code)) return w; }
        return f(w);
    });
}
const insideTernary = (t, i, code) => { let d = 0; for (let k = i - 1; k >= 0; k--) { if (!code[k]) continue; const c = t[k]; if (")]}".includes(c)) d++; else if ("([{".includes(c)) { if (d === 0) return false; d--; } else if (c === "?" && d === 0 && t[k + 1] !== "." && t[k + 1] !== "?" && t[k - 1] !== "?") return true; } return false; };
export const names = (t) => { const s = new Set(); rename(t, (w) => (s.add(w), w)); return s; };

/** Top-level statements: a `;` or the brace that closes a class, a function or a loop ends one. */
function statements(t) {
    const code = codeOf(t), out = [];
    let d = 0, from = 0;
    for (let i = 0; i < t.length; i++) {
        if (!code[i]) continue;
        const c = t[i];
        if ("([{".includes(c)) d++;
        else if (")]}".includes(c)) { d--; if (d === 0 && c === "}" && /^\s*(class|function|for|export function|if)\b/.test(t.slice(from, from + 40))) { out.push(t.slice(from, i + 1)); from = i + 1; } }
        else if (c === ";" && d === 0) { out.push(t.slice(from, i)); from = i + 1; }
    }
    if (t.slice(from).trim()) out.push(t.slice(from));
    return out.map((s) => s.trim()).filter(Boolean);
}
const inside = (t, open) => { // the text between the bracket at `open` and the one that closes it
    const code = codeOf(t); let d = 0;
    for (let i = open; i < t.length; i++) { if (!code[i]) continue; if ("([{".includes(t[i])) d++; else if (")]}".includes(t[i]) && --d === 0) return t.slice(open + 1, i); }
    throw new Error("not closed");
};

/** Map: name -> {text: what it is made of (the right side of `const name=`), kind: "const" | "let" | "class"}. */
export function pieces(file) {
    const P = new Map(), whole = readFileSync(file, "utf8");
    const text = whole.slice(0, whole.indexOf("export function run(M){"));
    const add = (name, t, kind = "const") => P.set(name, { name, text: t, kind });
    // An immediately called function that gives an object of functions: its own names, and its members, one by one.
    const flat = (name, t) => {
        const body = inside(t, t.indexOf("{")), own = new Map(), parts = [];
        let members = null;
        for (const s of statements(body)) {
            const m = /^(const|let)\s/.exec(s);
            if (/^return\s*\{/.test(s)) { members = inside(s, s.indexOf("{")); continue; }
            if (/^return\b/.test(s)) continue;
            for (const one of cut(s.slice(m[0].length), ",")) { const eq = one.indexOf("="), n = one.slice(0, eq).trim(), v = one.slice(eq + 1); if (n === "fl") members = inside(v, v.indexOf("{")); else { own.set(n, `${name}_${n}`); parts.push([n, v, m[1]]); } }
        }
        const re = (v) => rename(v, (w) => own.get(w) ?? w);
        for (const [n, v, kind] of parts) add(`${name}_${n}`, re(v), kind);
        for (const m of cut(members, ",")) {
            const s = m.trim(), method = /^([\w$]+)\(/.exec(s), pair = /^([\w$]+):/.exec(s);
            if (method) { const args = inside(s, s.indexOf("(")), rest = s.slice(method[0].length + args.length + 1).trim(); let b = inside(rest, 0); const one = /^return ([^;]*);?$/s.exec(b); add(`${name}$${method[1]}`, re(`(${args})=>${one && !one[1].startsWith("{") && cut(b.replace(/;$/, ""), ";").length === 1 ? one[1] : `{${b}}`}`)); }
            else if (pair) add(`${name}$${pair[1]}`, re(s.slice(pair[0].length)));
            else add(`${name}$${s}`, own.get(s));
        }
    };
    for (const s of statements(text)) {
        if (/^class /.test(s)) { add(/^class ([\w$]+)/.exec(s)[1], s, "class"); continue; }
        const m = /^(const|let)\s+/.exec(s);
        if (!m) { if (/^for\(const t of\["Document"/.test(s)) continue; if (/^\$/.test(s)) continue; throw new Error("link: " + s.slice(0, 80)); }
        for (const one of cut(s.slice(m[0].length), ",")) {
            const eq = one.indexOf("="), n = (eq < 0 ? one : one.slice(0, eq)).trim(), v = eq < 0 ? "null" : one.slice(eq + 1);
            if (n === "$fl" || n === "$fj") flat(n, v);
            else if (n === "NATIVE") for (const e of cut(inside(v, v.indexOf("{")), ",")) { const k = e.trim(); if (!k) continue; let id, rest; if (k[0] === "[") { const key = inside(k, 0); id = "std.dom." + JSON.parse(key.slice(key.indexOf("+") + 1)); rest = k.slice(key.length + 3); } else { const q = /^"([^"]+)":/.exec(k); id = q[1]; rest = k.slice(q[0].length); } add("NATIVE:" + id, rest); }
            else add(n, v, m[1]);
        }
    }
    for (const t of ["Document", "Element", "Window"]) { add(`NATIVE:std.dom.$${t}.addEventListener`, "(o,y,f)=>$fl.on($nn(o),y,f)"); add(`NATIVE:std.dom.$${t}.removeEventListener`, "(o,y,f)=>$fl.off($nn(o),y,f)"); }
    // The members of a String, a List and a Map, one by one; `$mem` keeps the rest, for a value whose kind is not known.
    const mem = P.get("$mem").text;
    for (const [kind, open, close] of [["String", 'if(typeof o=="string")switch(n){', "\nelse if(Array.isArray(o))switch(n){"], ["List", "\nelse if(Array.isArray(o))switch(n){", "\nelse if(o instanceof Map)"], ["Map", 'else if(o instanceof Map)switch($ko(a[0])?"":n){', "\nelse if(o instanceof $F||"], ["Number", "\nelse if(o instanceof $F||$I(o))switch(n){", "\nelse if(o instanceof $R)"]]) {
        const from = mem.indexOf(open) + open.length, body = mem.slice(from, mem.indexOf(close, from)).replace(/\}\s*$/, "");
        let waiting = [];
        for (const [labels, b] of cases(body)) { waiting.push(...labels); if (!b) continue; for (const l of waiting) if (l) P.set(`${kind}.${l}`, { name: `${kind}.${l}`, text: b, kind: "member" }); waiting = []; }
    }
    // Written $fl.text and $fj.parse where they are used.
    for (const p of P.values()) p.text = p.text.replace(/\$(fl|fj)\.([\w$]+)/g, "$$$1$$$2");
    return P;
}
function cases(body) {
    const code = codeOf(body), marks = [];
    let d = 0;
    for (let i = 0; i < body.length; i++) { if (code[i]) { if ("([{".includes(body[i])) d++; else if (")]}".includes(body[i])) d--; } if (d === 0 && code[i] && body.startsWith('case"', i)) { const e = body.indexOf('"', i + 5); marks.push([i, body.slice(i + 5, e), e + 2]); i = e + 1; } }
    return marks.map(([, name, from], k) => [[name], body.slice(from, marks[k + 1]?.[0] ?? body.length).trim()]);
}
/** One member of a kind as a function of its receiver and `n` arguments. */
export function member(P, kind, name, n) {
    const p = P.get(`${kind}.${name}`);
    if (!p) return null;
    let b = (name === "map" ? p.text.replace("a[0](x)", "a[0](x)??null") : p.text).replace(/\ba\[(\d)\]/g, (_, i) => (+i < n ? "pq"[i] ?? "z" : "undefined"));
    b = b.replace(/\ba\.length>1\?/g, n > 1 ? "true?" : "false?").replace(/\ba\.length\?/g, n ? "true?" : "false?");
    b = ternaries(b).replace(/undefined\?\?null/g, "null").replace(/undefined===undefined\?" ":undefined/g, '" "');
    const args = ["o", ...["p", "q"].slice(0, n)], one = /^return\b\s*/.test(b) && cut(b.replace(/;$/, ""), ";").length === 1;
    return `${args.length === 1 ? "o" : `(${args.join(",")})`}=>${one ? b.replace(/^return\b\s*/, "").replace(/;$/, "") : `{${b.replace(/^\{(.*)\}$/s, "$1")}}`}`;
}
/** true?a:b and false?a:b, decided. */
export function ternaries(t) {
    for (;;) {
        const m = /(?<![\w$.])(true|false)\?(?![.?])/.exec(t);
        if (!m) return t;
        const code = codeOf(t), from = m.index + m[0].length;
        let d = 0, q = 0, mid = -1, end = t.length;
        for (let i = from; i < t.length; i++) {
            if (!code[i]) continue;
            const c = t[i];
            if ("([{".includes(c)) d++;
            else if (")]}".includes(c)) { if (d === 0) { end = i; break; } d--; }
            else if (d === 0 && c === "?" && t[i + 1] !== "?" && t[i - 1] !== "?" && t[i + 1] !== ".") q++;
            else if (d === 0 && c === ":") { if (q === 0 && mid < 0) mid = i; else q--; }
            else if (d === 0 && (c === "," || c === ";") && mid >= 0) { end = i; break; }
        }
        t = t.slice(0, m.index) + (m[1] === "true" ? t.slice(from, mid) : t.slice(mid + 1, end)) + t.slice(end);
    }
}
/** Everything the names need, in an order where each class and constant comes before what uses it when it is made. */
export function link(P, roots, own = new Map()) {
    const want = new Map(), order = [], state = new Map();
    const get = (n) => own.get(n) ?? P.get(n);
    const visit = (n) => {
        if (state.has(n)) return; const p = get(n); if (!p) return;
        state.set(n, 1); want.set(n, p);
        for (const d of names(p.text)) if (d !== n) visit(d);
        order.push(n);
    };
    for (const r of roots) visit(r);
    return order.map((n) => want.get(n));
}
