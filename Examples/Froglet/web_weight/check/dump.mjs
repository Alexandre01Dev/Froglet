// The page as its visitor gets it: elements, attributes and texts, and for each element the declarations of the sheets that
// apply to it, in place of the names of its generated classes. What only the frog's own packing needs is left out (the
// templates it writes, their marks, scripts and links), so a page packed another way prints the same.

import { Element, Text } from "../../../../Tests/Froglet.Js.Tests/Web/dom/mini-dom.mjs";

const COMMAS = /,(?![^(]*\))/; // a comma that is in no parenthesis (the sheets nest none)

/** The rules of a sheet: {layer, order, when: the @media it is in, selector, body}. */
function rulesOf(sheet) {
    const rules = [], layers = [], other = [];
    const place = (name) => { if (!layers.includes(name)) layers.push(name); return layers.indexOf(name); };
    const read = (text, layer, when) => {
        for (let at = 0; at < text.length;) {
            const open = text.indexOf("{", at), stop = text.indexOf(";", at);
            if (stop >= 0 && (open < 0 || stop < open)) { // @layer a,b;  @import …;
                const line = text.slice(at, stop).trim();
                if (line.startsWith("@layer")) line.slice(6).split(",").forEach((name) => place(name.trim())); else if (line) other.push(line);
                at = stop + 1;
                continue;
            }
            if (open < 0) break;
            let close = open + 1;
            for (let depth = 1; close < text.length && depth; close++) depth += text[close] === "{" ? 1 : text[close] === "}" ? -1 : 0;
            const head = text.slice(at, open).trim(), body = text.slice(open + 1, close - 1);
            at = close;
            if (head.startsWith("@layer")) read(body, place(head.slice(6).trim()), when);
            else if (/^@(media|supports|container)/.test(head)) read(body, layer, when + head.replace(/\s+/g, " ") + " ");
            else if (head.startsWith("@")) other.push(`${head}{${body}}`);
            else for (const selector of head.split(COMMAS)) rules.push({ layer, order: rules.length, when, selector: selector.trim(), body });
        }
    };
    read(sheet.replace(/\/\*[\s\S]*?\*\//g, ""), Infinity, ""); // what is in no layer comes last
    return { rules, other };
}

/** A selector without what depends on a moment (`:hover`, `::before`, `:not(…)`), which is kept as `state`. */
function plain(selector) {
    const where = /:(?:where|is)\(([^()]*)\)/.exec(selector);
    if (where) return where[1].split(",").flatMap((one) => plain(selector.slice(0, where.index) + "\0" + one.trim() + "\0" + selector.slice(where.index + where[0].length)));
    const weight = selector.replace(/\0[^\0]*\0/g, ""); // :where() weighs nothing
    const count = (re) => (weight.match(re) ?? []).length;
    let state = "";
    // `html:where(:root)` leaves html and :root on one element: the element's name goes first in what is matched.
    const path = selector.replaceAll("\0", "").replace(/:root/g, "[data-the-root]").replace(/::?[a-z-]+(?:\([^)]*\))?/g, (s) => { state += s; return ""; }).replace(/\s*>\s*/g, " > ");
    return [{ path: path.split(" ").map((part) => (part === "" ? "*" : part)).join(" "), state, weight: count(/#/g) * 1e6 + count(/\.|\[|:(?!:)/g) * 1e3 + count(/(^|[\s>])[a-z]/g) }];
}

export function reader(doc, sheet, script) {
    const { rules, other } = rulesOf(sheet), names = new Set(), all = [];
    for (const rule of rules) for (const one of plain(rule.selector)) { all.push({ ...rule, ...one }); for (const m of one.path.matchAll(/\.([\w-]+)/g)) names.add(m[1]); }
    all.sort((a, b) => a.layer - b.layer || a.weight - b.weight || a.order - b.order);
    const text = sheet + script, asked = (name) => !name.startsWith("--") || text.includes(`var(${name}`);
    doc.documentElement.setAttribute("data-the-root", "");
    const unread = new Set(), out = [];
    const applied = (element) => {
        const held = new Map(); // `@media … :hover ` + property -> value
        for (const rule of all) {
            let fits = false;
            try { fits = element.matches(rule.path); } catch { unread.add(rule.selector); }
            if (fits) for (const d of rule.body.split(/;(?![^(]*\))/)) {
                const colon = d.indexOf(":"), name = d.slice(0, colon).trim();
                if (colon <= 0 || !asked(name)) continue;
                const key = `${rule.when}${rule.state ? rule.state + " " : ""}${name}`;
                held.delete(key);
                held.set(key, d.slice(colon + 1).trim());
            }
        }
        // `border` after `border-color` resets it: the one order between two properties that changes what is seen.
        const names = [...held.keys()];
        return names.map((name, i) => { const lost = names.slice(0, i).filter((n) => n.startsWith(name + "-")); return `${name}: ${held.get(name)}${lost.length ? ` (after ${lost.join(", ")})` : ""}`; }).sort();
    };
    const seen = new Map(); // the declarations of a set of rules, said once and then by number: a dump stays readable
    const styled = (element) => {
        const list = applied(element);
        if (list.length === 0) return "";
        const key = list.join("; ");
        if (seen.has(key)) return ` {style ${seen.get(key)}}`;
        seen.set(key, seen.size + 1);
        return ` {style ${seen.size} = ${key}}`;
    };
    const walk = (node, depth) => {
        const pad = "  ".repeat(depth);
        if (node instanceof Text) { const said = node.data.replace(/[\t\n\f\r ]+/g, " ").trim(); if (said) out.push(pad + JSON.stringify(said)); return; }
        if (!(node instanceof Element)) return;
        const name = node.localName, own = name === "template" && (node.hasAttribute("data-fx") || /^fx-/.test(node.id));
        if (own || name === "script" || name === "link" || name === "style") return;
        const attributes = node.attributes.filter((a) => a.name !== "data-fx" && a.name !== "data-the-root").map((a) => {
            const value = a.name === "class" ? a.value.split(/\s+/).filter((c) => c && !names.has(c)).join(" ") : a.value;
            return a.name === "class" && !value && a.value ? "" : ` ${a.name}=${JSON.stringify(value)}`;
        }).sort();
        out.push(`${pad}<${name}${attributes.join("")}>${styled(node)}`);
        for (const child of node.childNodes) walk(child, depth + 1);
        if (name === "template") { out.push(pad + "  #content"); for (const child of node.content.childNodes) walk(child, depth + 2); }
    };
    return () => {
        out.length = 0;
        seen.clear();
        walk(doc.documentElement, 0);
        for (const line of [...other, ...[...unread].map((s) => `rules of ${s}`)]) out.push(`sheet: ${line}`);
        return [...out];
    };
}
