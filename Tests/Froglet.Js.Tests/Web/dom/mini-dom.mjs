// A small DOM for Node, enough for a std.dom logic built for the web (Docs/froglet/dom.md) to run as in a browser:
// nodes, elements, templates, attributes, classList, inline style, events that bubble, a selector subset (type, #id,
// .class, [name], [name=value], [name~=value], *, the descendant and child combinators, lists) and an HTML reader for
// hand-written pages. serialize() writes a tree in one canonical form, the one LilyFrame's differential test compares
// with its native host's tree. Not a browser: no layout (sizes are 0), no CSS, no scripts.

const VOID = new Set(["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"]);

export class Event {
    constructor(type, init = {}) {
        this.type = type;
        this.bubbles = init.bubbles ?? false;
        Object.assign(this, init);
        this.target = null;
        this.currentTarget = null;
        this.defaultPrevented = false;
        this._stop = false;
    }
    preventDefault() { this.defaultPrevented = true; }
    stopPropagation() { this._stop = true; }
}

class Listeners {
    constructor() { this.map = new Map(); }
    add(type, f) { const list = this.map.get(type) ?? []; if (!list.includes(f)) list.push(f); this.map.set(type, list); }
    remove(type, f) { const list = this.map.get(type); if (list) { const i = list.indexOf(f); if (i >= 0) list.splice(i, 1); } }
    fire(type, event) { for (const f of [...(this.map.get(type) ?? [])]) f.call(event.currentTarget, event); }
}

export class Node {
    constructor(ownerDocument) {
        this.ownerDocument = ownerDocument;
        this.parentNode = null;
        this.childNodes = [];
        this._listeners = new Listeners();
    }
    get parentElement() { return this.parentNode instanceof Element ? this.parentNode : null; }
    get firstChild() { return this.childNodes[0] ?? null; }
    get nextSibling() { const p = this.parentNode; if (!p) return null; return p.childNodes[p.childNodes.indexOf(this) + 1] ?? null; }
    get children() { return this.childNodes.filter(n => n instanceof Element); }
    get firstElementChild() { return this.children[0] ?? null; }
    get lastElementChild() { const c = this.children; return c[c.length - 1] ?? null; }
    get childElementCount() { return this.children.length; }
    get textContent() { return this.childNodes.map(n => n.textContent).join(""); }
    set textContent(text) {
        for (const c of this.childNodes) c.parentNode = null;
        this.childNodes = [];
        if (text !== "") this._insert(this.ownerDocument.createTextNode(String(text)), null);
    }
    contains(node) { for (; node; node = node.parentNode) if (node === this) return true; return false; }
    _insert(node, before) {
        if (node.contains(this)) throw new Error("HierarchyRequestError");
        const nodes = node instanceof DocumentFragment ? [...node.childNodes] : [node];
        for (const n of nodes) {
            if (n.parentNode) n.parentNode._detach(n);
            n.parentNode = this;
            const at = before === null ? this.childNodes.length : this.childNodes.indexOf(before);
            if (at < 0) throw new Error("NotFoundError");
            this.childNodes.splice(at, 0, n);
        }
        return node;
    }
    _detach(n) { const i = this.childNodes.indexOf(n); if (i >= 0) this.childNodes.splice(i, 1); n.parentNode = null; }
    appendChild(n) { return this._insert(n, null); }
    append(...nodes) { for (const n of nodes) this._insert(typeof n === "string" ? this.ownerDocument.createTextNode(n) : n, null); }
    prepend(...nodes) { const first = this.firstChild; for (const n of nodes) this._insert(typeof n === "string" ? this.ownerDocument.createTextNode(n) : n, first); }
    insertBefore(n, before) { return this._insert(n, before ?? null); }
    removeChild(n) { this._detach(n); return n; }
    replaceChildren(...nodes) { for (const c of this.childNodes) c.parentNode = null; this.childNodes = []; this.append(...nodes); }
    remove() { if (this.parentNode) this.parentNode._detach(this); }
    replaceWith(n) { const p = this.parentNode; if (!p) return; p._insert(n, this); p._detach(this); }
    before(n) { if (this.parentNode) this.parentNode._insert(n, this); }
    after(n) { if (this.parentNode) this.parentNode._insert(n, this.nextSibling); }
    addEventListener(type, f) { this._listeners.add(type, f); }
    removeEventListener(type, f) { this._listeners.remove(type, f); }
    dispatchEvent(event) {
        event.target = this;
        const path = [];
        for (let n = this; n; n = n.parentNode ?? (n instanceof Document ? n.defaultView : null)) {
            path.push(n);
            if (n === n.ownerDocument?.defaultView) break;
        }
        for (const n of path) {
            event.currentTarget = n;
            n._listeners.fire(event.type, event);
            if (event._stop || !event.bubbles) break;
        }
        event.currentTarget = null;
        // A click's default action: a link (an <a href> around the target) to a fragment of this page moves to it.
        if (event.type === "click" && !event.defaultPrevented) this.ownerDocument?.defaultView?.history?._follow(this);
        return !event.defaultPrevented;
    }
    querySelector(s) { return this.querySelectorAll(s)[0] ?? null; }
    querySelectorAll(s) {
        const selector = parseSelector(s);
        const out = [];
        const walk = n => { for (const c of n.childNodes) if (c instanceof Element) { if (matchSelector(selector, c, this)) out.push(c); walk(c); } };
        walk(this);
        return out;
    }
}

export class Text extends Node {
    constructor(doc, data) { super(doc); this.data = data; }
    get nodeName() { return "#text"; }
    get textContent() { return this.data; }
    set textContent(v) { this.data = String(v); }
    cloneNode() { return new Text(this.ownerDocument, this.data); }
}

export class Comment extends Node {
    constructor(doc, data) { super(doc); this.data = data; }
    get nodeName() { return "#comment"; }
    get textContent() { return ""; }
    cloneNode() { return new Comment(this.ownerDocument, this.data); }
}

export class DocumentFragment extends Node {
    get nodeName() { return "#document-fragment"; }
    cloneNode(deep) { const f = new DocumentFragment(this.ownerDocument); if (deep) for (const c of this.childNodes) f.appendChild(c.cloneNode(true)); return f; }
}

export class DOMTokenList {
    constructor(element) { this.element = element; }
    get _tokens() { return (this.element.getAttribute("class") ?? "").split(/[\t\n\f\r ]+/).filter(Boolean); }
    _set(tokens) { this.element.setAttribute("class", [...new Set(tokens)].join(" ")); }
    add(...t) { this._set([...this._tokens, ...t]); }
    remove(...t) { if (this.element.hasAttribute("class")) this._set(this._tokens.filter(x => !t.includes(x))); }
    contains(t) { return this._tokens.includes(t); }
    toggle(t, force) {
        const has = this.contains(t);
        if (force === undefined ? has : !force) { if (has) this.remove(t); return false; }
        if (!has) this.add(t);
        return true;
    }
    replace(a, b) { const tokens = this._tokens; const i = tokens.indexOf(a); if (i < 0) return false; tokens[i] = b; this._set(tokens); return true; }
    get length() { return this._tokens.length; }
}

export class CSSStyleDeclaration {
    constructor(element) { this.element = element; }
    get _map() {
        const map = new Map();
        for (const part of (this.element.getAttribute("style") ?? "").split(";")) {
            const i = part.indexOf(":");
            if (i > 0) map.set(part.slice(0, i).trim(), part.slice(i + 1).trim());
        }
        return map;
    }
    _write(map) { const text = [...map].map(([k, v]) => `${k}: ${v};`).join(" "); if (text) this.element.setAttribute("style", text); else this.element.removeAttribute("style"); }
    setProperty(name, value) { const map = this._map; if (value === "" || value === null) map.delete(name); else map.set(name, String(value)); this._write(map); }
    removeProperty(name) { const map = this._map; const old = map.get(name) ?? ""; map.delete(name); this._write(map); return old; }
    getPropertyValue(name) { return this._map.get(name) ?? ""; }
}

export class Element extends Node {
    constructor(doc, localName) {
        super(doc);
        this.localName = localName.toLowerCase();
        this.attributes = [];
        this.classList = new DOMTokenList(this);
        this.style = new CSSStyleDeclaration(this);
        this.scrollTop = 0;
        this.scrollLeft = 0;
        this._value = null;
        this.checked = false;
    }
    get nodeName() { return this.localName.toUpperCase(); }
    get tagName() { return this.nodeName; }
    get clientWidth() { return 0; }
    get clientHeight() { return 0; }
    // (No layout: the boxes are 0, as the native host answers outside a window.)
    get offsetLeft() { return 0; }
    get offsetTop() { return 0; }
    get offsetWidth() { return 0; }
    get offsetHeight() { return 0; }
    // The box as drawn, a browser's DOMRect: zeros as above, unless a test page gives the element one in
    // data-mini-rect="left,top,width,height" (fractions included, which the logic reads rounded).
    getBoundingClientRect() {
        const [x, y, width, height] = (this.getAttribute("data-mini-rect") || "0,0,0,0").split(",").map(Number);
        return { x, y, width, height, left: x, top: y, right: x + width, bottom: y + height };
    }
    getAttribute(n) { const a = this.attributes.find(a => a.name === n.toLowerCase()); return a ? a.value : null; }
    setAttribute(n, v) { n = n.toLowerCase(); const a = this.attributes.find(a => a.name === n); if (a) a.value = String(v); else this.attributes.push({ name: n, value: String(v) }); }
    removeAttribute(n) { this.attributes = this.attributes.filter(a => a.name !== n.toLowerCase()); }
    hasAttribute(n) { return this.getAttribute(n) !== null; }
    toggleAttribute(n, force) { const has = this.hasAttribute(n); if (force === undefined ? has : !force) { this.removeAttribute(n); return false; } if (!has) this.setAttribute(n, ""); return true; }
    getAttributeNames() { return this.attributes.map(a => a.name); }
    get id() { return this.getAttribute("id") ?? ""; }
    set id(v) { this.setAttribute("id", v); }
    get className() { return this.getAttribute("class") ?? ""; }
    set className(v) { this.setAttribute("class", v); }
    get value() { return this._value ?? this.getAttribute("value") ?? (this.localName === "textarea" ? this.textContent : ""); }
    set value(v) { this._value = String(v); }
    matches(s) { return matchSelector(parseSelector(s), this, null); }
    closest(s) { const selector = parseSelector(s); for (let n = this; n instanceof Element; n = n.parentNode) if (matchSelector(selector, n, null)) return n; return null; }
    get previousElementSibling() { const p = this.parentNode; if (!p) return null; const c = p.children; return c[c.indexOf(this) - 1] ?? null; }
    get nextElementSibling() { const p = this.parentNode; if (!p) return null; const c = p.children; return c[c.indexOf(this) + 1] ?? null; }
    focus() { this.ownerDocument._active = this; }
    blur() { if (this.ownerDocument._active === this) this.ownerDocument._active = null; }
    scrollIntoView() {}
    set innerHTML(html) {
        const parsed = parseHTML("<body><template>" + html + "</template></body>").documentElement.querySelector("template").content;
        const adopt = n => { n.ownerDocument = this.ownerDocument; for (const c of n.childNodes) adopt(c); if (n instanceof HTMLTemplateElement) adopt(n.content); };
        const nodes = [...parsed.childNodes];
        nodes.forEach(adopt);
        (this instanceof HTMLTemplateElement ? this.content : this).replaceChildren(...nodes);
    }
    cloneNode(deep) {
        const e = this.ownerDocument.createElement(this.localName);
        e.attributes = this.attributes.map(a => ({ ...a }));
        if (deep) {
            for (const c of this.childNodes) e.appendChild(c.cloneNode(true));
            if (this instanceof HTMLTemplateElement) for (const c of this.content.childNodes) e.content.appendChild(c.cloneNode(true));
        }
        return e;
    }
}

export class HTMLTemplateElement extends Element {
    constructor(doc) { super(doc, "template"); this.content = new DocumentFragment(doc); }
}

export class Document extends Node {
    constructor() {
        super(null);
        this.ownerDocument = this;
        this._active = null;
        this.defaultView = null;
        this.documentElement = null;
    }
    get nodeName() { return "#document"; }
    get body() { return this.documentElement?.querySelector("body") ?? null; }
    get title() { const t = this.querySelector("title"); return t ? t.textContent : ""; }
    set title(v) {
        let t = this.querySelector("title");
        if (!t) { const head = this.querySelector("head"); if (!head) return; t = this.createElement("title"); head.appendChild(t); }
        t.textContent = v;
    }
    get activeElement() { return this._active ?? this.body; }
    createElement(name) { return name.toLowerCase() === "template" ? new HTMLTemplateElement(this) : new Element(this, name); }
    createTextNode(text) { return new Text(this, text); }
    createDocumentFragment() { return new DocumentFragment(this); }
    getElementById(id) { for (const e of this.querySelectorAll("*")) if (e.id === id) return e; return null; }
}

// ───────────────────────────── selectors ─────────────────────────────

function parseSelector(text) {
    const list = [];
    for (const part of String(text).split(",")) {
        const tokens = part.trim().match(/>|[^\s>]+/g);
        if (!tokens) throw new SyntaxError(`'${text}' is not a valid selector`);
        const steps = [];
        let combinator = " ";
        for (const token of tokens) {
            if (token === ">") { combinator = ">"; continue; }
            steps.push({ combinator, compound: parseCompound(token, text) });
            combinator = " ";
        }
        list.push(steps);
    }
    return list;
}

function parseCompound(token, text) {
    const re = /(\*)|([A-Za-z][\w-]*)|#([\w-]+)|\.([\w-]+)|\[([\w:-]+)(?:([~]?=)(?:"([^"]*)"|'([^']*)'|([^\]]*)))?\]/y;
    const parts = [];
    let at = 0;
    while (at < token.length) {
        re.lastIndex = at;
        const m = re.exec(token);
        if (!m) throw new SyntaxError(`'${text}' is not a valid selector`);
        at = re.lastIndex;
        if (m[1]) continue;
        if (m[2]) parts.push(e => e.localName === m[2].toLowerCase());
        else if (m[3]) parts.push(e => e.id === m[3]);
        else if (m[4]) parts.push(e => e.classList.contains(m[4]));
        else {
            const name = m[5], op = m[6], value = m[7] ?? m[8] ?? m[9];
            parts.push(e => {
                const v = e.getAttribute(name);
                if (v === null) return false;
                if (!op) return true;
                return op === "=" ? v === value : v.split(/\s+/).includes(value);
            });
        }
    }
    return e => parts.every(p => p(e));
}

function matchSelector(list, element, scope) {
    return list.some(steps => matchSteps(steps, steps.length - 1, element, scope));
}

function matchSteps(steps, index, element, scope) {
    if (!steps[index].compound(element)) return false;
    if (index === 0) return true;
    const combinator = steps[index].combinator;
    for (let p = element.parentNode; p instanceof Element && p !== scope; p = p.parentNode) {
        if (matchSteps(steps, index - 1, p, scope)) return true;
        if (combinator === ">") return false;
    }
    return false;
}

// ───────────────────────────── reading and writing HTML ─────────────────────────────

const ENTITIES = { amp: "&", lt: "<", gt: ">", quot: "\"", apos: "'", nbsp: " " };
const decode = s => s.replace(/&(#x[0-9a-fA-F]+|#[0-9]+|[A-Za-z]+);/g, (m, e) =>
    e[0] === "#" ? String.fromCodePoint(e[1] === "x" ? parseInt(e.slice(2), 16) : parseInt(e.slice(1), 10)) : ENTITIES[e] ?? m);

/** A document read from hand-written HTML: no error recovery beyond void elements and unclosed elements at the end. */
export function parseHTML(html) {
    const doc = new Document();
    const root = doc.createElement("html");
    doc.documentElement = root;
    doc.appendChild(root);
    const stack = [root];
    const top = () => { const n = stack[stack.length - 1]; return n instanceof HTMLTemplateElement ? n.content : n; };
    const re = /<!--[\s\S]*?-->|<!doctype[^>]*>|<\/([A-Za-z][\w-]*)\s*>|<([A-Za-z][\w-]*)((?:\s+[^\s=>\/]+(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s>]+))?)*)\s*(\/?)>|([^<]+|<)/gi;
    let m, rawEnd = null;
    while ((m = re.exec(html))) {
        if (rawEnd) {
            // The text of a script or style element, up to its end tag.
            const end = html.toLowerCase().indexOf(`</${rawEnd}`, m.index);
            const text = html.slice(m.index, end < 0 ? html.length : end);
            if (text) top().appendChild(doc.createTextNode(text));
            re.lastIndex = end < 0 ? html.length : end;
            rawEnd = null;
            continue;
        }
        if (m[0].startsWith("<!")) continue;
        if (m[1]) {
            const name = m[1].toLowerCase();
            for (let i = stack.length - 1; i > 0; i--) if (stack[i].localName === name) { stack.length = i; break; }
            continue;
        }
        if (m[2]) {
            const name = m[2].toLowerCase();
            if (name === "html") { readAttributes(root, m[3]); continue; }
            const e = doc.createElement(name);
            readAttributes(e, m[3]);
            top().appendChild(e);
            if (!VOID.has(name) && !m[4]) stack.push(e);
            if (name === "script" || name === "style") rawEnd = name;
            continue;
        }
        const text = decode(m[5]);
        top().appendChild(doc.createTextNode(text));
    }
    if (!root.querySelector("body")) {
        const body = doc.createElement("body");
        for (const c of [...root.childNodes]) if (!(c instanceof Element && c.localName === "head")) body.appendChild(c);
        root.appendChild(body);
    }
    return doc;
}

function readAttributes(element, text) {
    const re = /([^\s=>\/]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+)))?/g;
    let m;
    while ((m = re.exec(text))) if (!element.hasAttribute(m[1])) element.setAttribute(m[1], decode(m[2] ?? m[3] ?? m[4] ?? ""));
}

const escapeText = s => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/ /g, "&nbsp;");
const escapeAttribute = s => s.replace(/&/g, "&amp;").replace(/"/g, "&quot;").replace(/ /g, "&nbsp;");

/**
 * A tree in canonical form: one line per node, indented by depth; elements as <name a="v" ...> with attributes in
 * their order, text with its whitespace runs shown as one space (trimmed) and whitespace-only text left out, template
 * contents under "#content". The form LilyFrame's differential test writes for its native host's tree.
 */
export function serialize(node, depth = 0, out = []) {
    const pad = "  ".repeat(depth);
    if (node instanceof Text) {
        const text = node.data.replace(/[\t\n\f\r ]+/g, " ").trim();
        if (text) out.push(pad + JSON.stringify(text));
        return out;
    }
    if (node instanceof Comment) return out;
    if (node instanceof Element) {
        out.push(pad + "<" + node.localName + node.attributes.map(a => ` ${a.name}="${escapeAttribute(a.value)}"`).join("") + ">");
        if (node.localName === "script" || node.localName === "style") return out;
        for (const c of node.childNodes) serialize(c, depth + 1, out);
        if (node instanceof HTMLTemplateElement) {
            out.push(pad + "  #content");
            for (const c of node.content.childNodes) serialize(c, depth + 2, out);
        }
        return out;
    }
    for (const c of node.childNodes) serialize(c, depth, out);
    return out;
}

/** The page's address: what location reads, set by History (a URL resolved against the one before). */
export class Location {
    constructor(href) { this._url = new URL(href); this._history = null; }
    get pathname() { return this._url.pathname; }
    get search() { return this._url.search; }
    get hash() { return this._url.hash; }
    set hash(value) {
        // As a browser's: the fragment set (one leading # dropped); the same fragment again is no navigation.
        // (An empty one keeps its "#", as Location's setter, where URL's drops it.)
        const input = String(value).replace(/^#/, "");
        const url = new URL(this._url.href);
        url.hash = input;
        const href = input === "" ? withoutFragment(url.href) + "#" : url.href;
        if (fragment(href) !== fragment(this._url.href)) this._history._toFragment(href);
    }
    get href() { return this._url.href; }
}

const fragment = href => { const i = href.indexOf("#"); return i < 0 ? null : href.slice(i + 1); };
const withoutFragment = href => href.split("#")[0];

/**
 * The session history, as a browser keeps it: one step per pushState (the steps after the current one dropped),
 * replaceState rewriting the current one; back moves one step and fires popstate on window with that step's state.
 * (A browser fires it in a later task; here it is fired at once, so a step's output is the same on every run.)
 */
export class History {
    constructor(win, location) { this._win = win; this._location = location; location._history = this; this._steps = [{ state: null, url: location.href }]; this._at = 0; }
    get length() { return this._steps.length; }
    get state() { return this._steps[this._at].state; }
    pushState(state, _title, url) {
        this._steps.splice(this._at + 1);
        this._steps.push({ state, url: new URL(url, this._location.href).href });
        this._at++;
        this._location._url = new URL(this._steps[this._at].url);
    }
    replaceState(state, _title, url) {
        this._steps[this._at] = { state, url: new URL(url, this._location.href).href };
        this._location._url = new URL(this._steps[this._at].url);
    }
    back() {
        if (this._at === 0) return;
        const oldURL = this._location.href;
        this._at--;
        this._location._url = new URL(this._steps[this._at].url);
        this._win.dispatchEvent(new Event("popstate", { state: this._steps[this._at].state }));
        this._hashChanged(oldURL);
    }
    /**
     * A navigation to a fragment of this page (location.hash set, a link to "#…" followed): a new step with a null
     * state (the current one replaced when the address is the same), popstate, then hashchange when the fragment moved.
     */
    _toFragment(url) {
        const oldURL = this._location.href;
        if (url === oldURL) this._steps[this._at] = { state: null, url };
        else {
            this._steps.splice(this._at + 1);
            this._steps.push({ state: null, url });
            this._at++;
        }
        this._location._url = new URL(url);
        this._win.dispatchEvent(new Event("popstate", { state: null }));
        this._hashChanged(oldURL);
    }
    /** hashchange on window, after popstate (a browser queues it), when only the fragment moved. */
    _hashChanged(oldURL) {
        const newURL = this._location.href;
        if (withoutFragment(oldURL) === withoutFragment(newURL) && fragment(oldURL) !== fragment(newURL))
            this._win.dispatchEvent(new Event("hashchange", { oldURL, newURL }));
    }
    /** A click's default action on `target`: the link around it followed when it leads to a fragment of this page. */
    _follow(target) {
        let a = target;
        while (a && !(a instanceof Element && a.localName === "a" && a.hasAttribute("href"))) a = a.parentNode;
        if (!a) return;
        const url = new URL(a.getAttribute("href"), this._location.href).href;
        if (fragment(url) !== null && withoutFragment(url) === withoutFragment(this._location.href)) this._toFragment(url);
    }
}

/** The globals a module built for the web reaches (document, window, Node, Event…), set on globalThis. */
export function install(doc, address = "") {
    const win = new Node(doc);
    win.innerWidth = 1280;
    win.innerHeight = 800;
    doc.defaultView = win;
    const location = new Location(new URL(address, "http://localhost/").href);
    const history = new History(win, location);
    win.location = location;
    win.history = history;
    Object.assign(globalThis, {
        document: doc, window: win, Node, Element, Text, DocumentFragment, Document, HTMLTemplateElement, Event,
        DOMTokenList, CSSStyleDeclaration, location, history
    });
    return win;
}

export { escapeText };
