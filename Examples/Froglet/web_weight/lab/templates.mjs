// templates.mjs: what the templates that frog wrote in a page say of the elements made from them (flow.mjs reads it).
//
// The compiler refuses scripts, frames and the like in markup (FLET1912), but for an SVG's <title>, which the page's helpers refuse
// too: a template that holds one of these is left out, and its elements are checked when the page runs.
const REFUSED = /^(script|iframe|frame|frameset|object|embed|applet|portal|fencedframe|base|meta|link|noscript|style|title|set|animate|animatemotion|animatetransform|discard|handler|listener)$/i;

/** Every opening tag of a text of HTML: [name, attributes...]. An attribute's value may hold a `>`. */
export function tags(html) {
    const out = [];
    for (let i = html.indexOf("<"); i >= 0; i = html.indexOf("<", i + 1)) {
        const name = /^<([A-Za-z][^\s\/>]*)/.exec(html.slice(i, i + 80)); if (!name) continue;
        const names = [name[1]]; i += name[0].length;
        while (i < html.length && html[i] !== ">") {
            if (/[\s\/]/.test(html[i])) { i++; continue; }
            const from = i; while (i < html.length && !/[\s\/>=]/.test(html[i])) i++;
            names.push(html.slice(from, i));
            if (html[i] !== "=") continue;
            i++;
            if (html[i] === '"' || html[i] === "'") i = html.indexOf(html[i], i + 1) + 1; else while (i < html.length && !/[\s>]/.test(html[i])) i++;
            if (i <= 0) return out;
        }
        out.push(names);
    }
    return out;
}

/** id -> {holes: how many elements carry data-fx, root: whether it starts with an element, svg: whether that one carries data-fx-svg}. */
export function templatesOf(page) {
    const out = new Map(), start = page.indexOf("<!--fletx-templates-->"), end = page.indexOf("<!--/fletx-templates-->");
    if (start < 0 || end < 0) return out;
    for (const line of page.slice(start, end).split("\n<template id=\"").slice(1)) {
        const id = line.slice(0, line.indexOf('"')), html = line.slice(line.indexOf('">') + 2, line.lastIndexOf("</template>")), all = tags(html);
        if (all.some((t) => REFUSED.test(t[0]))) continue;
        out.set(id, { holes: all.filter((t) => t.slice(1).includes("data-fx")).length, root: html[0] === "<" && all.length > 0, svg: all[0]?.includes("data-fx-svg") ?? false });
    }
    return out;
}
