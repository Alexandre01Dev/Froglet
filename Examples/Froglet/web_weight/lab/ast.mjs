// ast.mjs: the last look at a page's module, runtime and program together, as a tree (run Node with --expose-internals: the
// parser is the one Node carries for itself).
//
//   import { parse, print, reach, squeeze } from "./ast.mjs";
//   const { body, kinds } = reach(parse(text), roots);   // without what nothing can reach
//   print(squeeze(body))                                 // in the short forms
//
// `reach` starts from what runs at the start and follows the names. A kind of value ($F a Float, $R a record, $Q a collection...)
// exists when something that is reached makes one: until then `v instanceof $F` is false, and what only that value would need
// is not reached. So a program without Floats has no Float code, wherever the runtime asks whether a value is one.
import { createRequire } from "node:module";

const acorn = createRequire(import.meta.url)("internal/deps/acorn/acorn/dist/acorn");
export const parse = (text) => acorn.parse(text, { ecmaVersion: "latest", sourceType: "module" });

const KEYS = new Map(); // node type -> the fields that hold nodes
const parts = (n) => { let k = KEYS.get(n.type); if (!k) KEYS.set(n.type, (k = Object.keys(n).filter((x) => !["type", "start", "end", "raw", "value", "name", "operator", "kind", "regex", "bigint"].includes(x) || (x === "value" && ["Property", "MethodDefinition", "PropertyDefinition"].includes(n.type))))); return k; };
/** Calls w(node, holder, key) for each node under `n`, itself not included. */
export const each = (n, w) => { for (const k of parts(n)) { const v = n[k]; if (Array.isArray(v)) for (let i = 0; i < v.length; i++) { if (v[i]?.type) w(v[i], v, i); } else if (v?.type) w(v, n, k); } };

const lit = (v) => ({ type: "Literal", value: v, raw: JSON.stringify(v) });
const isLit = (n, v) => n?.type === "Literal" && n.value === v && !n.regex && !n.bigint;
const truth = (n) => (n.type === "Literal" && !n.regex ? !!(n.bigint ? n.value : n.value) : ["ArrowFunctionExpression", "FunctionExpression", "ArrayExpression", "ObjectExpression", "ClassExpression", "NewExpression"].includes(n.type) ? true : undefined);
const pure = (n) => { if (["Literal", "Identifier", "ArrowFunctionExpression", "FunctionExpression", "ThisExpression"].includes(n.type)) return true; if (["ArrayExpression", "ObjectExpression", "Property", "UnaryExpression", "BinaryExpression", "LogicalExpression", "ConditionalExpression", "TemplateLiteral"].includes(n.type) && n.operator !== "delete") { let ok = true; each(n, (c) => { if (c.type !== "TemplateElement" && !pure(c)) ok = false; }); return ok; } if (n.type === "NewExpression") return ["Map", "Set", "WeakMap", "TextEncoder"].includes(n.callee.name) && n.arguments.every(pure); return false; };

/** A copy of a tree. */
export const clone = (n) => { if (Array.isArray(n)) return n.map(clone); if (!n || typeof n !== "object" || n instanceof RegExp) return n; const c = {}; for (const k of Object.keys(n)) if (k !== "start" && k !== "end") c[k] = clone(n[k]); return c; };

/** Constant parts decided, in place. `no`: the classes that nothing makes. */
export function fold(n, no) {
    const go = (x) => {
        each(x, (c, h, k) => { h[k] = go(c); });
        for (const k of parts(x)) if (Array.isArray(x[k])) x[k] = x[k].flatMap((c) => (c?.type === "Many" ? c.body : c?.type === "EmptyStatement" ? [] : [c]));
        switch (x.type) {
            case "BinaryExpression": {
                if (x.operator === "instanceof" && x.right.type === "Identifier" && no.has(x.right.name)) return lit(false);
                const a = x.left, b = x.right;
                if (a.type === "Literal" && b.type === "Literal" && !a.regex && !b.regex) { const f = { "===": (p, q) => p === q, "==": (p, q) => p === q, "!==": (p, q) => p !== q, "!=": (p, q) => p !== q }[x.operator]; if (f && typeof a.value === typeof b.value) return lit(f(a.value, b.value)); if (x.operator === "+" && typeof a.value === "string" && typeof b.value === "string") return lit(a.value + b.value); }
                return x;
            }
            case "UnaryExpression": if (x.operator === "!") { const t = truth(x.argument); if (t !== undefined && pure(x.argument)) return lit(!t); } return x;
            case "LogicalExpression": {
                const t = x.operator === "??" ? undefined : truth(x.left);
                if (x.operator === "&&") { if (t === true) return x.right; if (t === false) return x.left; if (isLit(x.right, true) && bool(x.left)) return x.left; if (isLit(x.right, false) && pure(x.left)) return x.right; }
                if (x.operator === "||") { if (t === false) return x.right; if (t === true) return x.left; if (isLit(x.right, false) && bool(x.left)) return x.left; }
                return x;
            }
            case "ConditionalExpression": { const t = truth(x.test); if (t === true) return x.consequent; if (t === false) return x.alternate; if (isLit(x.consequent, true) && isLit(x.alternate, false) && bool(x.test)) return x.test; return x; }
            case "IfStatement": {
                const t = truth(x.test);
                if (t === true) return x.consequent; if (t === false) return x.alternate ?? { type: "EmptyStatement" };
                if (x.alternate?.type === "EmptyStatement" || (x.alternate?.type === "BlockStatement" && !x.alternate.body.length)) x.alternate = null;
                if (!x.alternate && (x.consequent.type === "EmptyStatement" || (x.consequent.type === "BlockStatement" && !x.consequent.body.length)) && pure(x.test)) return { type: "EmptyStatement" };
                return x;
            }
            case "SwitchStatement": {
                if (x.discriminant.type !== "Literal") return x;
                const at = x.cases.findIndex((c) => c.test && c.test.type === "Literal" && c.test.value === x.discriminant.value), from = at >= 0 ? at : x.cases.findIndex((c) => !c.test);
                if (from < 0) return { type: "EmptyStatement" };
                const body = x.cases.slice(from).flatMap((c) => c.consequent), stop = body.findIndex((s) => ["ReturnStatement", "ThrowStatement", "BreakStatement", "ContinueStatement"].includes(s.type));
                const kept = stop < 0 ? body : body.slice(0, body[stop].type === "BreakStatement" ? stop : stop + 1); let inner = false; const seek = (s) => { if (s.type === "BreakStatement") inner = true; if (!["ArrowFunctionExpression", "ForStatement", "ForOfStatement", "SwitchStatement", "WhileStatement"].includes(s.type)) each(s, seek); }; kept.forEach(seek);
                return inner ? x : { type: "BlockStatement", body: kept };
            }
            case "BlockStatement": case "Program": {
                const stop = x.body.findIndex((s) => leaves(s));
                if (stop >= 0) x.body = x.body.filter((s, i) => i <= stop || s.type === "FunctionDeclaration");
                x.body = x.body.flatMap((s) => (s.type === "BlockStatement" && !s.body.some((y) => ["VariableDeclaration", "ClassDeclaration", "FunctionDeclaration"].includes(y.type)) ? s.body : [s]));
                return x;
            }
            default: return x;
        }
    };
    return go(n);
}
const leaves = (s) => s.type === "ReturnStatement" || s.type === "ThrowStatement" || s.type === "BreakStatement" || s.type === "ContinueStatement" || (s.type === "IfStatement" && !!s.alternate && leaves(s.consequent) && leaves(s.alternate)) || (s.type === "BlockStatement" && s.body.some(leaves));
const bool = (n) => (n.type === "BinaryExpression" && ["==", "!=", "===", "!==", "<", "<=", ">", ">=", "instanceof", "in"].includes(n.operator)) || (n.type === "UnaryExpression" && n.operator === "!") || (n.type === "Literal" && typeof n.value === "boolean") || (n.type === "LogicalExpression" && n.operator !== "??" && bool(n.left) && bool(n.right));

/** The names a tree reads that it does not declare itself; `mine`: only these count. */
export function names(n, mine) {
    const out = new Set();
    const go = (x) => { if (x.type === "Identifier") { if (mine.has(x.name)) out.add(x.name); return; } if (x.type === "MemberExpression" && !x.computed) { go(x.object); return; } if ((x.type === "Property" || x.type === "MethodDefinition" || x.type === "PropertyDefinition") && !x.computed) { if (x.value) go(x.value); return; } if (["LabeledStatement"].includes(x.type)) { go(x.body); return; } if (["BreakStatement", "ContinueStatement"].includes(x.type)) return; each(x, go); };
    go(n);
    return out;
}

/** The program without what nothing can reach. */
export function reach(ast) {
    // Every top-level name with what it is made of; the rest runs at the start.
    const defs = new Map(), run = [];
    for (const s of ast.body) {
        if (s.type === "ClassDeclaration") defs.set(s.id.name, { node: s, kind: "class" });
        else if (s.type === "VariableDeclaration" && s.declarations.every((d) => d.id.type === "Identifier")) for (const d of s.declarations) defs.set(d.id.name, { node: d.init, kind: "let" });
        else run.push(s);
    }
    const mine = new Set(defs.keys()), classes = [...defs].filter(([, d]) => d.kind === "class").map(([n]) => n);
    const made = new Set();
    let live, trees;
    for (let again = true; again; ) {
        again = false;
        const no = new Set(classes.filter((c) => !made.has(c)));
        live = new Set(); trees = new Map(); const order = [];
        const visit = (tree) => { for (const n of names(tree, mine)) if (!live.has(n)) { live.add(n); const d = defs.get(n), t = d.node ? fold(clone(d.node), no) : null; trees.set(n, t); if (t) visit(t); order.push(n); } };
        const start = run.map((s) => fold(clone(s), no)); start.forEach(visit);
        // A definition that does something when it is made (a table filled by a call) is kept only if it is named: these are pure.
        const find = (x) => { if (x.type === "NewExpression" && x.callee.type === "Identifier" && classes.includes(x.callee.name) && !made.has(x.callee.name)) { made.add(x.callee.name); again = true; } if (x.type === "ClassDeclaration" && x.superClass?.type === "Identifier" && !made.has(x.superClass.name)) { made.add(x.superClass.name); again = true; } each(x, find); };
        start.forEach(find); for (const t of trees.values()) if (t) find(t);
        if (!again) { trees.run = start; }
    }
    // A name for a function that only calls another one with what it was given is that other one.
    const alias = new Map();
    for (const [n, t] of trees) if (t?.type === "ArrowFunctionExpression" && t.body.type === "CallExpression" && t.body.callee.type === "Identifier" && mine.has(t.body.callee.name) && t.params.length === t.body.arguments.length && t.params.every((p, i) => p.type === "Identifier" && t.body.arguments[i].type === "Identifier" && t.body.arguments[i].name === p.name)) alias.set(n, t.body.callee.name);
    const real = (n) => { for (let k = 0; alias.has(n) && k < 99; k++) n = alias.get(n); return n; };
    if (alias.size) { const go = (x) => { if (x.type === "Identifier" && alias.has(x.name)) x.name = real(x.name); each(x, go); }; trees.run.forEach(go); for (const [n, t] of trees) if (t && n !== "run") go(t); for (const n of alias.keys()) live.delete(n); }
    // In the order they stood in: a class or a table comes before what uses it when it is made.
    const body = []; let decl = null;
    for (const [n, d] of defs) { if (!live.has(n)) continue; const t = trees.get(n); if (d.kind === "class") { body.push(t); decl = null; } else { if (!decl) body.push((decl = { type: "VariableDeclaration", kind: "let", declarations: [] })); decl.declarations.push({ type: "VariableDeclarator", id: { type: "Identifier", name: n }, init: t }); } }
    // An assignment to something that is gone.
    body.push(...trees.run);
    return { ast: { type: "Program", body }, kinds: made, live, gone: [...mine].filter((n) => !live.has(n)) };
}

// ---- The short forms of statements.
const asExpr = (s) => (s?.type === "ExpressionStatement" ? s.expression : s?.type === "BlockStatement" && s.body.length === 1 ? asExpr(s.body[0]) : s?.type === "BlockStatement" && s.body.length > 1 && s.body.every((x) => x.type === "ExpressionStatement") ? { type: "SequenceExpression", expressions: s.body.flatMap((x) => (x.expression.type === "SequenceExpression" ? x.expression.expressions : [x.expression])) } : null);
const asRet = (s) => (s?.type === "ReturnStatement" ? s : s?.type === "BlockStatement" && s.body.length === 1 ? asRet(s.body[0]) : null);
const not = (n) => (n.type === "UnaryExpression" && n.operator === "!" ? n.argument : n.type === "BinaryExpression" && { "==": "!=", "!=": "==", "===": "!==", "!==": "===" }[n.operator] ? { ...n, operator: { "==": "!=", "!=": "==", "===": "!==", "!==": "===" }[n.operator] } : { type: "UnaryExpression", operator: "!", prefix: true, argument: n });
export function squeeze(n) {
    const st = (e) => ({ type: "ExpressionStatement", expression: e });
    const go = (x) => {
        each(x, (c, h, k) => { h[k] = go(c); });
        if (x.type === "VariableDeclaration" && x.kind === "const") x.kind = "let";
        if (x.type === "ArrowFunctionExpression" && x.body.type === "BlockStatement") { const r = x.body.body.length === 1 && asRet(x.body.body[0]); if (r?.argument) { x.body = r.argument; x.expression = true; } }
        if (x.type === "IfStatement") {
            const a = asExpr(x.consequent), b = x.alternate && asExpr(x.alternate), ra = asRet(x.consequent), rb = x.alternate && asRet(x.alternate);
            if (a && !x.alternate) return st(x.test.type === "UnaryExpression" && x.test.operator === "!" ? { type: "LogicalExpression", operator: "||", left: x.test.argument, right: a } : { type: "LogicalExpression", operator: "&&", left: x.test, right: a });
            if (a && b) return st(x.test.type === "UnaryExpression" && x.test.operator === "!" ? { type: "ConditionalExpression", test: x.test.argument, consequent: b, alternate: a } : { type: "ConditionalExpression", test: x.test, consequent: a, alternate: b });
            if (ra?.argument && rb?.argument) return { type: "ReturnStatement", argument: { type: "ConditionalExpression", test: x.test, consequent: ra.argument, alternate: rb.argument } };
        }
        if (x.type === "BlockStatement" || x.type === "Program" || x.type === "SwitchCase") {
            const key = x.type === "SwitchCase" ? "consequent" : "body", out = [];
            for (const s of x[key]) {
                const p = out[out.length - 1];
                if (s.type === "EmptyStatement") continue;
                if (s.type === "VariableDeclaration" && p?.type === "VariableDeclaration" && p.kind === s.kind) { p.declarations.push(...s.declarations); continue; }
                // if (a) return b; return c   ->   return a ? b : c
                const rp = p?.type === "IfStatement" && !p.alternate && asRet(p.consequent);
                if (s.type === "ReturnStatement" && s.argument && rp?.argument) { out[out.length - 1] = { type: "ReturnStatement", argument: { type: "ConditionalExpression", test: p.test, consequent: rp.argument, alternate: s.argument } }; for (let q = out[out.length - 2]; q?.type === "IfStatement" && !q.alternate && asRet(q.consequent)?.argument; q = out[out.length - 2]) { const r = out.pop(); out[out.length - 1] = { type: "ReturnStatement", argument: { type: "ConditionalExpression", test: q.test, consequent: asRet(q.consequent).argument, alternate: r.argument } }; } continue; }
                if (s.type === "IfStatement" && p?.type === "ExpressionStatement") { s.test = { type: "SequenceExpression", expressions: [...(p.expression.type === "SequenceExpression" ? p.expression.expressions : [p.expression]), ...(s.test.type === "SequenceExpression" ? s.test.expressions : [s.test])] }; out[out.length - 1] = s; continue; }
                if (s.type === "ReturnStatement" && s.argument && p?.type === "ExpressionStatement") { out[out.length - 1] = { type: "ReturnStatement", argument: { type: "SequenceExpression", expressions: [...(p.expression.type === "SequenceExpression" ? p.expression.expressions : [p.expression]), ...(s.argument.type === "SequenceExpression" ? s.argument.expressions : [s.argument])] } }; continue; }
                out.push(s);
            }
            x[key] = out;
        }
        return x;
    };
    return go(go(n));
}

// ---- The text
const BIN = { "??": 4, "||": 4, "&&": 5, "|": 6, "^": 7, "&": 8, "==": 9, "!=": 9, "===": 9, "!==": 9, "<": 10, "<=": 10, ">": 10, ">=": 10, instanceof: 10, in: 10, "<<": 11, ">>": 11, ">>>": 11, "+": 12, "-": 12, "*": 13, "/": 13, "%": 13, "**": 14 };
const word = /[\w$]/;
export function print(ast) {
    const join = (a, o, b) => a + (word.test(a[a.length - 1]) && word.test(o[0]) ? " " : "") + o + ((word.test(o[o.length - 1]) && word.test(b[0])) || ((o === "+" || o === "-") && b[0] === o) ? " " : "") + b;
    const e = (n, min = 1) => { const [t, p] = x(n); return p < min ? `(${t})` : t; };
    const args = (l) => l.map((a) => e(a, 2)).join(",");
    const fnBody = (b) => (b.type === "BlockStatement" ? `{${list(b.body)}}` : ((t) => (t[0] === "{" ? `(${t})` : t))(e(b, 2)));
    const pat = (p) => (p.type === "AssignmentPattern" ? `${pat(p.left)}=${e(p.right, 2)}` : p.type === "RestElement" ? `...${pat(p.argument)}` : p.type === "ArrayPattern" ? `[${p.elements.map((y) => (y ? pat(y) : "")).join(",")}]` : p.type === "ObjectPattern" ? `{${p.properties.map((y) => (y.type === "RestElement" ? pat(y) : y.shorthand && (y.value.type === "Identifier" ? y.value.name === y.key.name : y.value.left?.name === y.key.name) ? pat(y.value) : `${key(y)}:${pat(y.value)}`)).join(",")}}` : e(p, 18));
    const key = (y) => (y.computed ? `[${e(y.key, 2)}]` : y.key.type === "Identifier" ? y.key.name : /^[A-Za-z_$][\w$]*$/.test(String(y.key.value)) ? String(y.key.value) : y.key.raw);
    const x = (n) => {
        switch (n.type) {
            case "Identifier": return [n.name, 20];
            case "ThisExpression": return ["this", 20]; case "Super": return ["super", 20];
            case "Literal": if (n.regex || n.bigint) return [n.raw, 20]; if (n.value === true) return ["!0", 15]; if (n.value === false) return ["!1", 15]; return [n.raw, typeof n.value === "number" ? 19.5 : 20];
            case "TemplateLiteral": return ["`" + n.quasis.map((q, i) => q.value.raw + (i < n.expressions.length ? "${" + e(n.expressions[i]) + "}" : "")).join("") + "`", 20];
            case "TaggedTemplateExpression": return [e(n.tag, 18) + e(n.quasi), 18];
            case "ArrayExpression": return [`[${n.elements.map((a) => (a ? e(a, 2) : "")).join(",")}]`, 20];
            case "ObjectExpression": return [`{${n.properties.map((p) => (p.type === "SpreadElement" ? `...${e(p.argument, 2)}` : p.method || p.kind !== "init" ? `${p.kind !== "init" ? p.kind + " " : ""}${key(p)}(${p.value.params.map(pat).join(",")})${fnBody(p.value.body)}` : p.shorthand && p.value.type === "Identifier" && p.value.name === p.key.name ? p.key.name : `${key(p)}:${e(p.value, 2)}`)).join(",")}}`, 20];
            case "SpreadElement": return [`...${e(n.argument, 2)}`, 2];
            case "ArrowFunctionExpression": { const one = n.params.length === 1 && n.params[0].type === "Identifier"; return [`${n.async ? "async " : ""}${one ? n.params[0].name : `(${n.params.map(pat).join(",")})`}=>${fnBody(n.body)}`, 2]; }
            case "FunctionExpression": return [`${n.async ? "async " : ""}function${n.generator ? "*" : ""}${n.id ? " " + n.id.name : ""}(${n.params.map(pat).join(",")})${fnBody(n.body)}`, 20];
            case "ClassExpression": return [cls(n), 20];
            case "SequenceExpression": return [n.expressions.map((y) => e(y, 2)).join(","), 1];
            case "AssignmentExpression": return [`${n.left.type.endsWith("Pattern") ? pat(n.left) : e(n.left, 18)}${n.operator}${e(n.right, 2)}`, 2];
            case "ConditionalExpression": return [`${e(n.test, 4)}?${e(n.consequent, 2)}:${e(n.alternate, 2)}`, 3];
            case "LogicalExpression": case "BinaryExpression": { const p = BIN[n.operator], mix = (y) => y.type === "LogicalExpression" && (y.operator === "??") !== (n.operator === "??") && n.type === "LogicalExpression"; const l = mix(n.left) ? `(${x(n.left)[0]})` : e(n.left, n.operator === "**" ? 16 : p), r = mix(n.right) ? `(${x(n.right)[0]})` : e(n.right, n.operator === "&&" || n.operator === "||" ? p : p + 1); return [join(l, n.operator, r), p]; }
            case "UnaryExpression": { const t = e(n.argument, 15); return [n.operator + ((word.test(n.operator[n.operator.length - 1]) && word.test(t[0])) || (n.operator === t[0] && "+-".includes(t[0])) ? " " : "") + t, 15]; }
            case "UpdateExpression": return n.prefix ? [n.operator + e(n.argument, 18), 15] : [e(n.argument, 18) + n.operator, 16];
            case "AwaitExpression": return [`await ${e(n.argument, 15)}`, 15];
            case "YieldExpression": { const t = n.argument ? e(n.argument, 2) : ""; return [`yield${n.delegate ? "*" : t && word.test(t[0]) ? " " : ""}${t}`, 2]; }
            case "NewExpression": { let c = e(n.callee, 18); if (/\(/.test(c) && n.callee.type !== "Identifier") c = `(${c})`; return n.arguments.length ? [`new ${c}(${args(n.arguments)})`, 19] : [`new ${c}`, 17]; }
            case "CallExpression": return [`${e(n.callee, 18)}${n.optional ? "?." : ""}(${args(n.arguments)})`, 18];
            case "MemberExpression": { const o = n.object.type === "Literal" && typeof n.object.value === "number" ? `(${n.object.raw})` : e(n.object, 18); return [n.computed ? `${o}${n.optional ? "?." : ""}[${e(n.property)}]` : `${o}${n.optional ? "?." : "."}${n.property.name}`, 18]; }
            case "ChainExpression": return [x(n.expression)[0], 17.5];
            case "ImportExpression": return [`import(${e(n.source, 2)})`, 18];
            case "MetaProperty": return [`${n.meta.name}.${n.property.name}`, 20];
            default: throw new Error("print " + n.type);
        }
    };
    const cls = (n) => `class${n.id ? " " + n.id.name : ""}${n.superClass ? ` extends ${e(n.superClass, 18)}` : ""}{${n.body.body.map((m) => (m.type === "PropertyDefinition" ? `${m.static ? "static " : ""}${key(m)}${m.value ? "=" + e(m.value, 2) : ""};` : `${m.static ? "static " : ""}${m.kind === "get" || m.kind === "set" ? m.kind + " " : ""}${key(m)}(${m.value.params.map(pat).join(",")})${fnBody(m.value.body)}`)).join("")}}`;
    const decl = (n) => `${n.kind} ${n.declarations.map((d) => (d.init ? `${pat(d.id)}=${e(d.init, 2)}` : pat(d.id))).join(",")}`;
    const list = (l) => l.map(s).join("").replace(/;$/, "");
    const dangling = (n) => (n.type === "BlockStatement" ? n.body.length === 1 && dangling(n.body[0]) : n.type === "IfStatement" ? !n.alternate || dangling(n.alternate) : ["ForStatement", "ForOfStatement", "ForInStatement", "WhileStatement", "LabeledStatement"].includes(n.type) ? dangling(n.body) : false);
    const one = (n) => (n.type === "BlockStatement" && n.body.length === 1 && !["VariableDeclaration", "ClassDeclaration", "FunctionDeclaration"].includes(n.body[0].type) ? s(n.body[0]) : s(n));
    const s = (n) => {
        switch (n.type) {
            case "ExpressionStatement": { const t = e(n.expression); return (/^(\{|function\b|class\b|let\[)/.test(t) ? `(${t})` : t) + ";"; }
            case "VariableDeclaration": return decl(n) + ";";
            case "ClassDeclaration": return cls(n);
            case "FunctionDeclaration": return `${n.async ? "async " : ""}function${n.generator ? "*" : ""} ${n.id.name}(${n.params.map(pat).join(",")})${fnBody(n.body)}`;
            case "ReturnStatement": { if (!n.argument) return "return;"; const t = e(n.argument); return `return${word.test(t[0]) ? " " : ""}${t};`; }
            case "ThrowStatement": { const t = e(n.argument); return `throw${word.test(t[0]) ? " " : ""}${t};`; }
            case "IfStatement": { let a = one(n.consequent); if (n.alternate) { const inner = n.consequent.type === "BlockStatement" && n.consequent.body.length === 1 ? n.consequent.body[0] : n.consequent; if (dangling(inner)) a = `{${a.replace(/;$/, "")}}`; } const b = n.alternate ? one(n.alternate) : ""; return `if(${e(n.test)})${a}${b ? `else${word.test(b[0]) ? " " : ""}${b}` : ""}`; }
            case "BlockStatement": return `{${list(n.body)}}`;
            case "ForStatement": return `for(${n.init ? (n.init.type === "VariableDeclaration" ? decl(n.init) : e(n.init)) : ""};${n.test ? e(n.test) : ""};${n.update ? e(n.update) : ""})${one(n.body)}`;
            case "ForOfStatement": case "ForInStatement": { const l = n.left.type === "VariableDeclaration" ? decl(n.left) : pat(n.left), w = n.type === "ForOfStatement" ? "of" : "in", r = e(n.right, 2); return `for(${l}${word.test(l[l.length - 1]) ? " " : ""}${w}${word.test(r[0]) ? " " : ""}${r})${one(n.body)}`; }
            case "WhileStatement": return `for(;${e(n.test)};)${one(n.body)}`;
            case "DoWhileStatement": { const b = one(n.body); return `do${word.test(b[0]) ? " " : ""}${b}while(${e(n.test)});`; }
            case "BreakStatement": return n.label ? `break ${n.label.name};` : "break;";
            case "ContinueStatement": return n.label ? `continue ${n.label.name};` : "continue;";
            case "LabeledStatement": return `${n.label.name}:${s(n.body)}`;
            case "EmptyStatement": return ";";
            case "SwitchStatement": return `switch(${e(n.discriminant)}){${n.cases.map((c) => (c.test ? `case${((t) => (word.test(t[0]) ? " " : "") + t)(e(c.test))}:` : "default:") + c.consequent.map(s).join("")).join("").replace(/;$/, "")}}`;
            case "TryStatement": return `try{${list(n.block.body)}}${n.handler ? `catch${n.handler.param ? `(${pat(n.handler.param)})` : ""}{${list(n.handler.body.body)}}` : ""}${n.finalizer ? `finally{${list(n.finalizer.body)}}` : ""}`;
            case "ExportNamedDeclaration": return n.declaration ? `export ${s(n.declaration)}` : `export{${n.specifiers.map((y) => { const as = y.exported.type === "Literal" ? (/^[A-Za-z_$][\w$]*$/.test(y.exported.value) ? y.exported.value : y.exported.raw) : y.exported.name; return y.local.name === as ? as : `${y.local.name} as ${as}`; }).join(",")}}${n.source ? `from${n.source.raw}` : ""};`;
            case "ImportDeclaration": return `import{${n.specifiers.map((y) => (y.local.name === y.imported.name ? y.local.name : `${y.imported.name} as ${y.local.name}`)).join(",")}}from${n.source.raw};`;
            default: throw new Error("print " + n.type);
        }
    };
    return list(ast.body);
}
