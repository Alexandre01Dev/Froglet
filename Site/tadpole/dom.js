// Small tools of the page: elements, icons, the width of a text, and the menus.
const DRAWN = new Set(["svg", "g", "path", "circle", "ellipse", "rect", "line", "polygon", "defs", "clipPath"]);

/** An element: h("button", { class: "field", onclick: … }, "text", child). A null child or attribute is left out. */
export function h(tag, props = {}, ...children) {
    const element = DRAWN.has(tag) ? document.createElementNS("http://www.w3.org/2000/svg", tag) : document.createElement(tag);
    for (const [name, value] of Object.entries(props)) {
        if (value === null || value === undefined || value === false) continue;
        if (name.startsWith("on")) element.addEventListener(name.slice(2), value);
        else if (name === "style") for (const [key, one] of Object.entries(value)) element.style.setProperty(key, one);
        else element.setAttribute(name, value === true ? "" : value);
    }
    element.append(...children.flat().filter((child) => child !== null && child !== undefined && child !== false));
    return element;
}

const ICONS = {
    start: "M5 3.4v9.2L12.2 8z", stop: "M4.6 4.6h6.8v6.8H4.6z", plus: "M8 3.4v9.2M3.4 8h9.2", tidy: "M2.8 4.4h10.4M2.8 8h6.4M2.8 11.6h8.4",
    undo: "M5.6 3.4 2.8 6.2 5.6 9M3 6.2h6.6a3.3 3.3 0 0 1 0 6.6H7.4", redo: "M10.4 3.4l2.8 2.8L10.4 9M13 6.2H6.4a3.3 3.3 0 0 0 0 6.6h2.2",
    close: "M4.4 4.4l7.2 7.2M11.6 4.4l-7.2 7.2", down: "M4.4 6.4 8 10l3.6-3.6",
};
export const icon = (name, filled = false) => h("svg", { class: "icon", viewBox: "0 0 16 16", "aria-hidden": "true" }, h("path", { d: ICONS[name], fill: filled ? "currentColor" : "none", stroke: "currentColor", "stroke-width": filled ? 1.4 : 1.8, "stroke-linecap": "round", "stroke-linejoin": "round" }));

// ---- the width of a text, as the style sheet writes it in a node
const FONTS = { title: "800 14px Nunito, system-ui, sans-serif", code: '500 11px "JetBrains Mono", ui-monospace, monospace', label: "600 13px Nunito, system-ui, sans-serif", field: '500 12.5px "JetBrains Mono", ui-monospace, monospace' };
const pen = document.createElement("canvas").getContext("2d"), widths = new Map();
export function measure(text, kind) {
    const key = kind + text;
    if (!widths.has(key)) { pen.font = FONTS[kind]; widths.set(key, pen.measureText(text).width); }
    return widths.get(key);
}
export const forgetWidths = () => widths.clear();

export const calm = matchMedia("(prefers-reduced-motion: reduce)");
export const coarse = matchMedia("(pointer: coarse)");
export const wait = (ms) => new Promise((done) => setTimeout(done, ms));

// ---- menus
let open = null;
/**
 * A list to choose from, beside a place of the page: `items` are { title, code, hint, group, current, act }. With `search`,
 * a field sifts them. Arrows move, Enter chooses, Escape closes, and the focus goes back where it was. Answers close().
 */
export function menu({ root, place, items, label, search = "", groups = {}, empty = "", wide = false, onclose }) {
    open?.();
    const before = document.activeElement, list = h("div", { class: "menu-list", role: "listbox", "aria-label": label, tabindex: "-1" });
    const field = search ? h("input", { type: "text", class: "menu-search", placeholder: search, "aria-label": search, autocomplete: "off", spellcheck: "false" }) : null;
    const box = h("div", { class: `t-menu${wide ? " wide" : ""}` }, field, list);
    let shown = [], at = -1, typed = "", timer = 0;
    const close = (back = true) => {
        if (open !== close) return;
        open = null;
        box.remove();
        for (const [target, type, f] of heard) target.removeEventListener(type, f, true);
        onclose?.();
        if (back && before?.isConnected) before.focus({ preventScroll: true });
    };
    const choose = (item) => { close(); item.act(); };
    const go = (next) => {
        if (shown.length === 0) return;
        shown[at]?.line.setAttribute("aria-selected", "false");
        at = (next + shown.length) % shown.length;
        const { line } = shown[at];
        line.setAttribute("aria-selected", "true");
        const top = line.offsetTop, low = top + line.offsetHeight;
        if (top < list.scrollTop) list.scrollTop = top - 6; else if (low > list.scrollTop + list.clientHeight) list.scrollTop = low - list.clientHeight + 6;
        (field ?? list).setAttribute("aria-activedescendant", line.id);
    };
    const draw = (want = "") => {
        const low = want.trim().toLowerCase(), found = items.filter((item) => !low || `${item.title} ${item.code ?? ""}`.toLowerCase().includes(low));
        list.replaceChildren();
        shown = [];
        let group = null;
        for (const item of found) {
            if (item.group && item.group !== group && groups[item.group]) list.append(h("p", { class: "menu-group" }, groups[item.group]));
            group = item.group;
            const line = h("div", { class: "menu-line", role: "option", id: `menu-${Math.random().toString(36).slice(2)}`, "aria-selected": "false", "aria-current": item.current ? "true" : null, onclick: () => choose(item), onpointermove: () => { const i = shown.findIndex((one) => one.line === line); if (i !== at) go(i); } },
                item.ink ? h("i", { class: "menu-ink", style: { "--ink": item.ink } }) : null, h("span", { class: item.mono ? "menu-code first" : "" }, item.title), item.code ? h("span", { class: "menu-code" }, item.code) : null);
            shown.push({ item, line });
            list.append(line);
        }
        if (found.length === 0) list.append(h("p", { class: "menu-group" }, empty));
        at = -1;
        if (shown.length > 0) go(Math.max(0, low ? 0 : shown.findIndex(({ item }) => item.current)));
    };
    const keys = (event) => {
        if (event.key === "ArrowDown" || event.key === "ArrowUp") go(at + (event.key === "ArrowDown" ? 1 : -1));
        else if (event.key === "Home" && !field) go(0);
        else if (event.key === "End" && !field) go(shown.length - 1);
        else if (event.key === "Enter" || (event.key === " " && !field)) { if (shown[at]) choose(shown[at].item); }
        else if (event.key === "Escape") close();
        else if (event.key === "Tab") { close(); return; }
        else {
            if (!field && event.key.length === 1 && !event.ctrlKey && !event.metaKey) {
                clearTimeout(timer);
                timer = setTimeout(() => (typed = ""), 700);
                typed += event.key.toLowerCase();
                const i = shown.findIndex(({ item }) => item.title.toLowerCase().split(/[.\s]/).some((part) => part.startsWith(typed)));
                if (i >= 0) go(i);
            }
            return;
        }
        event.preventDefault();
        event.stopPropagation();
    };
    box.addEventListener("keydown", keys);
    field?.addEventListener("input", () => draw(field.value));
    root.append(box);
    draw();
    // The menu stands under its place, or above it when the window ends there.
    const size = box.getBoundingClientRect(), origin = root.getBoundingClientRect(), width = document.documentElement.clientWidth;
    const left = Math.max(8, Math.min(place.left, width - size.width - 8)), under = place.bottom + 6, top = under + size.height > innerHeight - 8 && place.top - 6 - size.height > 8 ? place.top - 6 - size.height : under;
    box.style.left = `${left - origin.left}px`;
    box.style.top = `${top - origin.top}px`;
    const outside = (event) => { if (!box.contains(event.target)) close(false); };
    const heard = [[document, "pointerdown", outside], [window, "resize", () => close(false)]];
    for (const [target, type, f] of heard) target.addEventListener(type, f, true);
    open = close;
    (field ?? list).focus({ preventScroll: true });
    return { close, pick: (title) => { const i = shown.findIndex(({ item }) => item.title === title); if (i >= 0) go(i); return i >= 0 ? shown[i].item : null; }, take: () => shown[at] && choose(shown[at].item) };
}
export const closeMenu = () => open?.(false);

/** A small sheet with a field, for fingers: what stands in a node is too small to be typed in there. */
export function ask({ root, place, label, value, done, numeric = false }) {
    open?.();
    const field = h("input", { type: "text", value, "aria-label": label, autocomplete: "off", autocapitalize: "off", spellcheck: "false", inputmode: numeric ? "decimal" : null });
    const close = () => { if (open !== close) return; open = null; box.remove(); document.removeEventListener("pointerdown", outside, true); };
    const outside = (event) => { if (!box.contains(event.target)) close(); };
    const box = h("form", { class: "t-menu ask", onsubmit: (event) => { event.preventDefault(); const said = field.value; close(); done(said); } }, h("label", {}, label, field), h("button", { type: "submit" }, "OK"));
    root.append(box);
    const size = box.getBoundingClientRect(), origin = root.getBoundingClientRect(), width = document.documentElement.clientWidth;
    box.style.left = `${Math.max(8, Math.min(place.left, width - size.width - 8)) - origin.left}px`;
    box.style.top = `${place.bottom + 8 - origin.top}px`;
    document.addEventListener("pointerdown", outside, true);
    open = close;
    field.focus();
    field.select();
}
