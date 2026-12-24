// The graph on the screen: its frames, its nodes, their pins and the wires, and what a hand does with them. A board changes no
// program: it says what the hand did (on.write, on.join, on.loose…), the editor writes the text, and the graph comes back
// from that text.
import { ask, calm, coarse, h, icon, measure, menu } from "./dom.js";
import { fits } from "./edits.js";
import { inkOf } from "./graph.js";
import { layout, SIGNS } from "./layout.js";
import { tadpole } from "./swimmer.js";
import { pinAt, wayOf } from "./wires.js";

const SIDE = 26, POOL = 50, FOOT = 16, LABEL = 34, ALONE = 20, BETWEEN = 22, NEAR = 30, LEAST = .72;
const { abs, hypot, max, min, round } = Math;
const stacked = matchMedia("(max-width: 900px)"); // the graph stands over the code, not beside it
const mix = (a, b, t) => a + (b - a) * t;

export class Board {
    /**
     * `on` holds what the editor hears: write(node, pin, text), sign(node, text), join(from, to), loose(from, place),
     * pin(from, place), open(node), pick(node or null), hover(node or null), remove(node), rename(node, name), add(place).
     * A board without it is a drawing: nothing in it can be changed. In a `fixed` one, only the pins and the texts answer. One
     * that `grows` is as high as its graph where the page is narrow. A small graph is drawn larger, up to `most`. Where it
     * `begins`, a tadpole waits at the first box of the program.
     */
    constructor(element, { say, root, on = null, most = 1, fixed = false, grows = false, begins = false }) {
        Object.assign(this, { element, say, root, on, most, fixed, grows, tall: 0, cut: false, view: { x: 0, y: 0, k: 1 }, parts: [], moved: new Map(), items: new Map(), ways: new Map(), picked: null, held: null, free: false, turn: 0, path: null, worths: new Map(), broken: new Map() });
        this.wires = h("svg", { class: "wires", "aria-hidden": "true" });
        this.live = h("path", { class: "live", d: "" });
        this.top = h("svg", { class: "wires over", "aria-hidden": "true" }, this.live);
        this.waiting = begins ? tadpole(this.top, .7) : null;
        this.waiting?.element.classList.add("waiting");
        this.frames = h("div", { class: "frames" });
        this.world = h("div", { class: "world" }, this.frames, this.wires, this.top);
        element.replaceChildren(this.world);
        element.classList.toggle("still", !on);
        if (on) this.listen();
        this.width = element.clientWidth;
        new ResizeObserver(() => {
            if (abs(element.clientWidth - this.width) < 2) return;
            this.width = element.clientWidth;
            if (this.parts.length > 0) this.tidy(false);
        }).observe(element);
    }

    // ---- the drawing
    get nodes() { return this.parts.flatMap((part) => part.graph.nodes); }
    node(id) { return this.nodes.find((node) => node.id === id) ?? null; }
    /** Shows graphs, one frame each: [{ key, graph, label }]. A node that was there before slides to its new place. */
    show(parts, { animate = true, fit = true } = {}) {
        const { activeElement } = document, key = this.element.contains(activeElement) ? activeElement.dataset.key : null, order = this.nodes.map((node) => node.id);
        const old = new Map(this.nodes.map((node) => [node.id, { x: node.x, y: node.y }])), narrow = this.width < 620;
        const scale = narrow ? .82 : this.width < 760 ? .9 : 1, label = this.label = parts.length > 1 ? LABEL : ALONE;
        this.parts = parts;
        if (this.grows) { if (stacked.matches) this.element.dataset.high = "own"; else { delete this.element.dataset.high; this.element.style.height = ""; } }
        const own = this.element.dataset.high === "own", high = own ? Infinity : (this.element.clientHeight - 16) / scale;
        let y = 0;
        for (const part of parts) {
            // The last frame has the height that the others leave.
            const edge = this.waiting && !part.graph.begin ? POOL : SIDE;
            const { nodes } = part.graph, name = `${part.graph.file}/${part.graph.name}`, last = part === parts.at(-1);
            const size = layout(part.graph, { measure, width: (this.width - 16) / scale - edge - SIDE, height: last && !own ? max(160, high - y - label - FOOT) : Infinity, before: this.broken.get(name) });
            this.broken.set(name, size.broken);
            for (const node of nodes) {
                const put = this.moved.get(node.id); // what a hand moved stays where it was put
                if (put) Object.assign(node, put);
                size.w = max(size.w, node.x + node.w);
                size.h = max(size.h, node.y + node.h);
            }
            Object.assign(part, { x: 0, y, edge, w: size.w + edge + SIDE, h: size.h + label + FOOT });
            for (const node of nodes) { node.x += edge; node.y += y + label; node.goal = { x: node.x, y: node.y }; }
            y += part.h + BETWEEN;
        }
        const wide = max(...parts.map((part) => part.w));
        for (const part of parts) part.w = narrow ? wide : part.w;
        // Frames: a graph that is alone needs none.
        this.frames.replaceChildren(...parts.filter(() => parts.length > 1).map((part) => h("div", { class: `frame ${part.key}`, style: { left: `${part.x}px`, top: `${part.y}px`, width: `${part.w}px`, height: `${part.h}px` } }, h("div", { class: "frame-label" }, part.label))));
        // Nodes
        const items = new Map();
        for (const node of this.nodes) {
            const known = this.items.get(node.id), element = known ?? h("div", { class: "t-node", role: "group" });
            element.className = `t-node role-${node.role}${node.sign || node.icon === "not" ? " asks" : ""}${node.h === node.head ? " bare" : ""}${node.trial ? " trial" : ""}`;
            element.dataset.id = node.id;
            element.dataset.key = node.id;
            element.setAttribute("aria-label", [node.title, node.code].filter(Boolean).join(", "));
            element.style.width = `${node.w}px`;
            element.style.height = `${node.h}px`;
            element.replaceChildren(...this.inside(node));
            if (!known) { this.world.insertBefore(element, this.top); if (animate && old.size > 0 && !calm.matches) element.classList.add("comes"); }
            items.set(node.id, element);
        }
        for (const [id, element] of this.items) if (!items.has(id)) element.remove();
        this.items = items;
        // The box that had the focus is gone: the one before it takes its place.
        if (order.includes(this.roved) && !items.has(this.roved)) this.roved = order.slice(0, order.indexOf(this.roved)).findLast((id) => items.has(id));
        this.rove();
        this.drawWires();
        if (this.picked && !items.has(this.picked)) this.picked = null;
        this.mark();
        this.slide(old, animate);
        if (fit && !this.free) this.fit(animate && old.size > 0);
        if (key) (this.element.querySelector(`[data-key="${CSS.escape(key)}"]`) ?? items.get(this.roved))?.focus({ preventScroll: true });
    }
    /** The Tab key finds one box, then what is in it; the arrows go from box to box. */
    rove(id = this.roved) {
        if (!this.on) return;
        this.roved = this.items.has(id) ? id : this.nodes[0]?.id;
        for (const [one, element] of this.items) {
            const step = one === this.roved ? 0 : -1;
            element.tabIndex = step;
            for (const button of element.querySelectorAll("button:not(.remove)")) button.tabIndex = step;
        }
    }
    /** Every box goes back where the drawing puts it, and the whole is in view. */
    tidy(animate = true) {
        this.free = false;
        this.moved.clear();
        this.broken.clear();
        this.show(this.parts, { animate });
        this.fit(animate, true);
    }
    drawWires() {
        this.ways.clear();
        this.wires.replaceChildren();
        for (const part of this.parts) {
            const lanes = new Map();
            for (const wire of part.graph.wires) {
                const own = `${wire.from.id}.${wire.out}`, lane = wire.kind === "run" ? max(0, wire.from.exits.findIndex((exit) => exit.id === wire.out)) % 4 : lanes.get(own) ?? lanes.set(own, lanes.size % 3).get(own);
                const path = h("path", { class: `wire ${wire.kind}${wire.trial ? " trial" : ""}`, "data-id": wire.id, style: wire.kind === "value" ? { "--ink": wire.colour } : {} });
                this.wires.append(path);
                this.ways.set(wire.id, { wire, path, lane, nodes: part.graph.nodes });
            }
        }
        // A call and the function it calls, when both are shown, are joined by a pale arrow.
        for (const part of this.parts) for (const node of part.graph.nodes) {
            const goal = node.calls && this.parts.find((other) => other.graph.begin && other.graph.file === node.calls.file && other.graph.name === node.calls.name)?.graph.begin;
            if (!goal || goal === node) continue;
            const path = h("path", { class: "wire call" }), point = h("path", { class: "call-end" }), id = `${node.id}>${goal.id}`;
            this.wires.append(path, point);
            this.ways.set(id, { call: true, from: node, to: goal, path, point });
        }
    }
    /** Writes the way of every wire, from where the nodes are now. */
    trace() {
        const start = this.start();
        if (this.waiting) { this.waiting.element.style.display = start ? "" : "none"; if (start) this.waiting.put(start.x, start.y, 0, 0, .8); }
        for (const way of this.ways.values()) {
            if (!way.call) { way.path.setAttribute("d", wayOf(way.wire, way.nodes, way.lane)); continue; }
            // It passes on the right of the name of the frame it goes into.
            const i = this.parts.findIndex((part) => part.graph.nodes.includes(way.to)), named = (this.frames.children[i]?.querySelector(".frame-label > *")?.offsetWidth ?? 0) + this.parts[i].x + SIDE + 9;
            const a = { x: way.from.x + way.from.w - 34, y: way.from.y + way.from.h }, b = { x: min(way.to.x + way.to.w - 14, max(way.to.x + 30, named, min(way.to.x + way.to.w - 24, a.x))), y: way.to.y - 3 }, reach = (b.y - a.y) * .5;
            way.path.setAttribute("d", `M${a.x},${a.y}C${a.x},${a.y + reach} ${b.x},${b.y - reach} ${b.x},${b.y - 4}`);
            way.point.setAttribute("d", `M${b.x - 5},${b.y - 7}L${b.x},${b.y}L${b.x + 5},${b.y - 7}`);
        }
    }
    /** Where the tadpole waits: before the first box of the program. */
    start() {
        const node = this.parts.find((part) => !part.graph.begin)?.graph.flow[0]?.node;
        return node?.pins.run ? { x: node.x - 21, y: node.y + node.pins.run.y } : null;
    }
    slide(old, animate) {
        const turn = ++this.turn, list = this.nodes, put = () => { for (const node of list) this.items.get(node.id).style.transform = `translate(${node.x}px,${node.y}px)`; this.trace(); };
        const from = new Map(list.map((node) => [node, old.get(node.id) ?? node.goal]));
        if (!animate || calm.matches || ![...from].some(([node, at]) => abs(at.x - node.goal.x) + abs(at.y - node.goal.y) > 1)) { put(); return; }
        let start = 0;
        const step = (now) => {
            if (turn !== this.turn) return;
            start ||= now;
            const t = min(1, (now - start) / 340), part = 1 - (1 - t) ** 3;
            for (const [node, at] of from) { node.x = mix(at.x, node.goal.x, part); node.y = mix(at.y, node.goal.y, part); }
            put();
            if (t < 1) requestAnimationFrame(step);
        };
        step(performance.now());
        // A page in the background draws nothing: the nodes are in place all the same.
        setTimeout(() => { if (turn === this.turn) { for (const node of list) Object.assign(node, node.goal); put(); } }, 420);
    }

    // ---- a node
    inside(node) {
        const { say, on } = this, key = (part) => `${node.id}/${part}`, out = [];
        const name = node.calls && on ? h("button", { type: "button", class: "title opens", "data-key": key("title"), title: say.open.replace("[name]", node.calls.name), onclick: () => on.open(node) }, node.title) : h("b", { class: "title" }, node.title);
        const code = !node.code ? null : node.rename && on ? h("button", { type: "button", class: "code renames", "data-key": key("name"), title: say.rename, onclick: () => this.edit(node, "name") }, node.code) : h("span", { class: "code" }, node.code);
        out.push(h("div", { class: "head", style: { height: `${node.head}px` } }, name, code || node.file ? h("div", { class: "under" }, code, node.file ? h("span", { class: "file" }, node.file) : null) : null));
        const pin = (id, side, kind, ink, label, full) => h(on ? "button" : "span", { type: on ? "button" : null, class: `t-pin ${side} ${kind}${full ? " full" : ""}`, "data-pin": id, "data-key": key(id), "aria-label": on ? label : null, "aria-hidden": on ? null : "true", style: { top: `${node.pins[id].y}px`, "--ink": ink } });
        const row = (y, side, ...inner) => h("div", { class: `row ${side}`, style: { top: `${y}px` } }, ...inner);
        const wires = this.parts.flatMap((part) => part.graph.wires);
        if (node.runs) out.push(pin("run", "in", "run", null, say.pinRunIn, true));
        for (const one of node.inputs) {
            const label = one.name || node.title;
            out.push(pin(one.id, "in", "value", inkOf(one.type), say.pinIn.replace("[name]", label), one.wired));
            out.push(row(node.pins[one.id].y, "in", one.name ? h("span", { class: "name" }, one.name) : null, this.holds(node, one, label)));
        }
        if (node.sign) out.push(row(node.signAt, "in", h(on ? "button" : "span", { type: on ? "button" : null, class: "sign", "data-key": key("sign"), "aria-haspopup": on ? "listbox" : null, onclick: on ? (event) => this.signs(node, event.currentTarget) : null }, h("b", {}, node.sign.text), " ", SIGNS[node.sign.text], on ? icon("down") : null)));
        for (const one of node.exits) {
            const tone = one.id === "yes" || one.id === "no" ? ` ${one.id}` : "";
            out.push(pin(one.id, "out", `run${tone}`, null, say.pinRunOut.replace("[name]", one.name || node.title), true));
            if (one.name) out.push(row(node.pins[one.id].y, `out${tone}`, h("span", { class: "name" }, one.name)));
        }
        for (const one of node.outputs) {
            out.push(pin(one.id, "out", "value", inkOf(one.type), say.pinOut.replace("[name]", one.name || node.title), wires.some((wire) => wire.from === node && wire.out === one.id)));
            out.push(row(node.pins[one.id].y, "out", one.variable ? h("span", { class: "pill", style: { "--ink": one.ink } }, one.name) : one.name ? h("span", { class: "name" }, one.name) : null));
        }
        if (on && node.letter === "s") out.push(h("button", { type: "button", class: "remove", "aria-label": say.remove, title: say.remove, tabindex: "-1", onclick: () => on.remove(node) }, icon("close")));
        return out;
    }
    /** What a pin holds: the pill of a variable, a list of values, or a text one can write in. */
    holds(node, pin, label) {
        if (pin.variable) return h("span", { class: "pill", style: { "--ink": pin.ink } }, pin.variable);
        if (pin.wired) return null;
        const key = `${node.id}/${pin.id}/field`, text = [];
        let at = 0;
        for (const one of pin.inks) { text.push(pin.text.slice(at, one.start), h("span", { class: "ink", style: { "--ink": one.colour } }, pin.text.slice(one.start, one.end))); at = one.end; }
        text.push(pin.text.slice(at));
        const words = h("span", { class: "words" }, text);
        if (!this.on) return h("span", { class: "field" }, words);
        if (pin.choices) return h("button", { type: "button", class: "field lists", "data-key": key, "aria-haspopup": "listbox", "aria-label": `${label}: ${pin.text}`, onclick: (event) => this.values(node, pin, label, event.currentTarget) }, words, icon("down"));
        return h("button", { type: "button", class: "field", "data-key": key, "aria-label": `${label}: ${pin.text}`, onclick: () => this.edit(node, pin.id) }, words);
    }
    values(node, pin, label, anchor) {
        return menu({ root: this.root, place: anchor.getBoundingClientRect(), label, items: pin.choices.map((one) => ({ title: one, mono: true, current: one === pin.text, act: () => this.on.write(node, pin, one) })) });
    }
    signs(node, anchor) {
        const list = node.sign.both ? ["&&", "||"] : ["==", "!=", "<", "<=", ">", ">="];
        return menu({ root: this.root, place: anchor.getBoundingClientRect(), label: node.title, items: list.map((one) => ({ title: SIGNS[one], code: one, current: one === node.sign.text, act: () => this.on.sign(node, one) })) });
    }
    /** Opens the text of a pin, or the name of a function, to write in it. */
    edit(node, id) {
        const named = id === "name", pin = named ? { text: node.rename.name } : node.inputs.find((one) => one.id === id), numeric = pin.type === "Int" || pin.type === "Float";
        const place = this.element.querySelector(`[data-key="${CSS.escape(named ? `${node.id}/name` : `${node.id}/${id}/field`)}"]`);
        const done = (text) => (named ? this.on.rename(node, text.trim()) : this.on.write(node, pin, text));
        if (coarse.matches) { ask({ root: this.root, place: place.getBoundingClientRect(), label: named ? this.say.rename : pin.name || node.title, value: pin.text, numeric: numeric && /^-?[\d.]*$/.test(pin.text), done }); return null; }
        const field = h("input", { type: "text", class: `${named ? "code" : "field"} open`, value: pin.text, "aria-label": pin.name || node.title, spellcheck: "false", autocomplete: "off", style: { width: `${min(230, max(place.offsetWidth, measure(pin.text, named ? "code" : "field") + 30))}px` } });
        let over = false;
        const end = (keep) => {
            if (over) return;
            over = true;
            const { value } = field;
            field.replaceWith(place);
            if (keep === "key") place.focus({ preventScroll: true });
            if (keep && value.trim() && value.trim() !== pin.text) done(value);
        };
        field.addEventListener("input", () => (field.style.width = `${min(230, max(34, measure(field.value, named ? "code" : "field") + 30))}px`));
        field.addEventListener("keydown", (event) => {
            event.stopPropagation();
            // The same key must not press the button of a card that opens now.
            if (event.key === "Enter") { event.preventDefault(); end("key"); } else if (event.key === "Escape") { over = true; field.replaceWith(place); place.focus({ preventScroll: true }); }
            else if ((event.key === "ArrowUp" || event.key === "ArrowDown") && /^-?\d+$/.test(field.value)) { field.value = String(+field.value + (event.key === "ArrowUp" ? 1 : -1)); event.preventDefault(); }
        });
        field.addEventListener("blur", () => end(true));
        place.replaceWith(field);
        field.focus({ preventScroll: true });
        field.select();
        return field;
    }

    // ---- the view
    /** The whole in view; when its words would be too small to read, a part of it, unless one asks for the `whole`. */
    fit(smooth = true, whole = false) {
        const wide = max(1, ...this.parts.map((part) => part.x + part.w)), high = max(1, ...this.parts.map((part) => part.y + part.h)), { element } = this;
        const own = element.dataset.high === "own", room = { w: this.width - 16, h: element.clientHeight - 16 };
        const all = min(own ? 1 : this.most, room.w / wide, own ? Infinity : room.h / high), k = own ? all : max(whole ? .45 : LEAST, all), { view } = this;
        const along = (size, free, before) => (size > free + 1 ? min(8, max(free + 8 - size, before)) : (free + 16 - size) / 2);
        this.cut = !own && all < k;
        // It does not go back while one works in it: what stands under it would jump.
        if (own) element.style.height = `${this.tall = max(this.tall, round(high * k + 16))}px`;
        this.look({ k, x: along(wide * k, room.w, view.x), y: own ? 8 : along(high * k, room.h, view.y) }, smooth);
    }
    /** Keeps a node in view while the program runs, where only a part of the graph is. */
    follow(node) { if (this.cut || this.free) this.reveal(node); }
    look(view, smooth = false) {
        this.view = view;
        this.world.classList.toggle("glides", smooth && !calm.matches);
        this.world.style.transform = `translate(${view.x}px,${view.y}px) scale(${view.k})`;
        this.element.style.setProperty("--dot", `${24 * view.k}px`);
        this.element.style.setProperty("--dx", `${view.x}px`);
        this.element.style.setProperty("--dy", `${view.y}px`);
    }
    zoom(k, x, y) {
        const { view } = this, next = max(.4, min(1.8, k));
        this.free = true;
        this.look({ k: next, x: x - (x - view.x) * next / view.k, y: y - (y - view.y) * next / view.k });
    }
    /** The node goes in view, if it is not. */
    reveal(node) {
        const { view, element } = this, left = view.x + node.goal.x * view.k, top = view.y + node.goal.y * view.k, right = left + node.w * view.k, low = top + node.h * view.k;
        const dx = left < 8 ? 8 - left : right > element.clientWidth - 8 ? element.clientWidth - 8 - right : 0, dy = top < 8 ? 8 - top : low > element.clientHeight - 8 ? element.clientHeight - 8 - low : 0;
        if (dx || dy) this.look({ ...view, x: view.x + dx, y: view.y + dy }, true);
    }
    /** From a point of the window to the drawing, and back. */
    inWorld(event) { const box = this.element.getBoundingClientRect(); return { x: (event.clientX - box.left - this.view.x) / this.view.k, y: (event.clientY - box.top - this.view.y) / this.view.k }; }
    onScreen({ x, y }) { const box = this.element.getBoundingClientRect(); return { x: box.left + this.view.x + x * this.view.k, y: box.top + this.view.y + y * this.view.k }; }
    pinOnScreen(node, id) { return this.onScreen({ x: node.goal.x + node.pins[id].x, y: node.goal.y + node.pins[id].y }); }

    // ---- what is lit
    /** The nodes under the caret, the one that runs, those that ran, and the ones that are wrong. */
    mark({ picked = this.picked, now = null, path = this.path, wrong = this.wrong } = {}) {
        Object.assign(this, { picked, path, wrong });
        for (const [id, element] of this.items) {
            element.classList.toggle("picked", id === picked);
            element.classList.toggle("now", id === now);
            element.classList.toggle("quiet", Boolean(path) && !path.nodes.has(id));
            element.classList.toggle("wrong", wrong?.node === id);
        }
        for (const [id, { path: line, wire, call, from }] of this.ways) {
            const quiet = Boolean(path) && (call ? !path.nodes.has(from.id) : wire.kind === "value" ? !path.nodes.has(wire.to.id) : !path.wires.has(id));
            // A wire that was taken passes over the pale ones.
            if (!quiet && line.classList.contains("quiet") && !call) this.wires.append(line);
            line.classList.toggle("quiet", quiet);
            line.classList.toggle("wrong", Boolean(wrong?.wire) && wrong.wire === id);
        }
    }
    /** What the variables of a node are worth while the program runs: a flag on its upper edge. */
    worth(node, id, text) {
        const element = this.items.get(node.id), name = node.outputs.find((pin) => pin.id === id)?.name;
        if (!element || !name) return;
        let flag = this.worths.get(node.id);
        if (!flag?.isConnected) { flag = h("span", { class: "worth" }); element.append(flag); this.worths.set(node.id, flag); }
        const known = [...flag.children].find((one) => one.dataset.name === name), tag = known ?? flag.appendChild(h("i", { "data-name": name }));
        tag.textContent = `${name} = ${text}`;
        tag.classList.remove("beats");
        void tag.offsetWidth;
        tag.classList.add("beats");
    }
    clearWorths() { for (const flag of this.worths.values()) flag.remove(); this.worths.clear(); }

    // ---- the hand
    listen() {
        const { element, on } = this;
        const fingers = new Map();
        let hold = null, pinch = null;
        const within = (event) => { const box = element.getBoundingClientRect(); return { x: event.clientX - box.left, y: event.clientY - box.top }; };
        element.addEventListener("pointerdown", (event) => {
            if (event.button !== 0) return;
            const { target } = event;
            fingers.set(event.pointerId, within(event));
            if (fingers.size === 2) { const [a, b] = [...fingers.values()]; pinch = { long: hypot(a.x - b.x, a.y - b.y), k: this.view.k }; hold = null; this.drop(); return; }
            const node = this.node(target.closest(".t-node")?.dataset.id), pin = target.closest(".t-pin");
            if (pin && node) {
                event.preventDefault();
                hold = { kind: "wire", from: { node, id: pin.dataset.pin, side: pin.classList.contains("in") ? "in" : "out", run: pin.classList.contains("run") }, x: event.clientX, y: event.clientY, far: false, pin };
                element.setPointerCapture(event.pointerId);
                return;
            }
            if (target.closest("button, input") || this.fixed) return;
            if (node && event.pointerType === "mouse") hold = { kind: "node", node, x: event.clientX, y: event.clientY, from: { ...node.goal }, far: false };
            else hold = { kind: "ground", node, x: event.clientX, y: event.clientY, view: { ...this.view }, far: false };
        });
        element.addEventListener("pointermove", (event) => {
            if (fingers.has(event.pointerId)) fingers.set(event.pointerId, within(event));
            if (pinch && fingers.size === 2 && !this.fixed) { const [a, b] = [...fingers.values()]; this.zoom(pinch.k * hypot(a.x - b.x, a.y - b.y) / pinch.long, (a.x + b.x) / 2, (a.y + b.y) / 2); return; }
            if (!hold || this.fixed) return;
            const dx = event.clientX - hold.x, dy = event.clientY - hold.y;
            if (!hold.far) {
                if (hypot(dx, dy) < 5) return;
                hold.far = true;
                if (!element.hasPointerCapture(event.pointerId)) element.setPointerCapture(event.pointerId);
                if (hold.kind === "wire") this.pullFrom(hold.from);
                element.classList.toggle("drags", hold.kind !== "wire");
            }
            if (hold.kind === "wire") this.pullTo(this.inWorld(event));
            else if (hold.kind === "node") {
                const { node } = hold, part = this.parts.find((one) => one.graph.nodes.includes(node));
                node.x = max(part.x + 8, hold.from.x + dx / this.view.k);
                node.y = max(part.y + this.label - 4, hold.from.y + dy / this.view.k);
                node.goal = { x: node.x, y: node.y };
                this.moved.set(node.id, { x: node.x - part.x - part.edge, y: node.y - part.y - this.label });
                this.items.get(node.id).style.transform = `translate(${node.x}px,${node.y}px)`;
                this.stretch(part);
                this.trace();
            } else { this.free = true; this.look({ ...hold.view, x: hold.view.x + dx, y: hold.view.y + dy }); }
        });
        const up = (event) => {
            fingers.delete(event.pointerId);
            if (fingers.size < 2) pinch = null;
            const own = hold;
            hold = null;
            element.classList.remove("drags");
            if (!own) return;
            if (event.type === "pointercancel") { this.drop(); return; }
            if (own.kind === "wire") {
                if (!own.far) { own.pin.focus({ preventScroll: true }); on.pin(own.from, own.pin.getBoundingClientRect()); return; }
                const { held } = this;
                if (held?.to) { this.drop(); on.join(own.from, held.to); return; }
                const over = this.nodeUnder(this.inWorld(event));
                if (over) { this.drop(); return; }
                on.loose(own.from, { left: event.clientX, right: event.clientX, top: event.clientY, bottom: event.clientY });
            } else if (!own.far) {
                // A finger opens a function anywhere on the head of its call.
                if (own.node?.calls && event.pointerType !== "mouse" && this.inWorld(event).y < own.node.y + own.node.head) on.open(own.node); else on.pick(own.node ?? null);
            }
        };
        element.addEventListener("pointerup", up);
        element.addEventListener("pointercancel", up);
        element.addEventListener("click", (event) => {
            // A pin answers the keyboard too: Enter opens what its wire can do.
            const pin = event.detail === 0 && event.target.closest(".t-pin"), node = pin && this.node(pin.closest(".t-node").dataset.id);
            if (node) on.pin({ node, id: pin.dataset.pin, side: pin.classList.contains("in") ? "in" : "out", run: pin.classList.contains("run") }, pin.getBoundingClientRect());
        });
        element.addEventListener("dblclick", (event) => {
            const node = this.node(event.target.closest(".t-node")?.dataset.id);
            if (event.target.closest(".t-pin, .field, .sign, input")) return;
            if (node) { if (node.calls) on.open(node); return; }
            on.add({ left: event.clientX, right: event.clientX, top: event.clientY, bottom: event.clientY });
        });
        element.addEventListener("pointerover", (event) => { if (event.pointerType === "mouse" && !hold) on.hover(this.node(event.target.closest(".t-node")?.dataset.id)); });
        element.addEventListener("pointerleave", () => on.hover(null));
        element.addEventListener("wheel", (event) => {
            if (this.fixed || (!event.ctrlKey && !event.metaKey)) return; // the wheel alone scrolls the page
            event.preventDefault();
            const at = within(event);
            this.zoom(this.view.k * Math.exp(-event.deltaY * .006), at.x, at.y);
        }, { passive: false });
        element.addEventListener("focusin", (event) => { const { id } = event.target.closest(".t-node")?.dataset ?? {}; if (id && id !== this.roved) this.rove(id); });
        element.addEventListener("keydown", (event) => {
            const node = event.target.classList.contains("t-node") ? this.node(event.target.dataset.id) : null;
            if (!node) return;
            if (event.key === "Delete" || event.key === "Backspace") { event.preventDefault(); on.remove(node); }
            else if (event.key === "Enter" || event.key === " ") { event.preventDefault(); if (node.calls && this.picked === node.id) on.open(node); else on.pick(node); }
            else if (event.key === "F2" && node.rename) { event.preventDefault(); this.edit(node, "name"); }
            else if (event.key.startsWith("Arrow")) {
                event.preventDefault();
                const [dx, dy] = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[event.key];
                let best = null, least = Infinity;
                for (const other of this.nodes) {
                    const x = other.goal.x - node.goal.x, y = other.goal.y - node.goal.y, along = x * dx + y * dy, aside = abs(x * dy + y * dx);
                    if (other !== node && along > 12 && along + aside * 2 < least) { best = other; least = along + aside * 2; }
                }
                if (best) { this.items.get(best.id).focus({ preventScroll: true }); on.pick(best); }
            }
        });
    }
    /** A frame grows with the nodes a hand moves in it. */
    stretch(part) {
        const box = this.frames.children[this.parts.indexOf(part)];
        if (!box) return;
        const wide = max(...part.graph.nodes.map((node) => node.x + node.w)) - part.x + SIDE, high = max(...part.graph.nodes.map((node) => node.y + node.h)) - part.y + FOOT;
        box.style.width = `${max(part.w, wide)}px`;
        box.style.height = `${max(part.h, high)}px`;
    }
    nodeUnder({ x, y }) { return this.nodes.find((node) => x >= node.x - 4 && x <= node.x + node.w + 4 && y >= node.y - 4 && y <= node.y + node.h + 4) ?? null; }
    /** The pins a wire from here can reach. */
    goals(from) {
        const type = (node, id) => (from.side === "out" ? node.outputs : node.inputs).find((pin) => pin.id === id)?.type ?? "", own = from.run ? "" : type(from.node, from.id), out = [];
        // A wire stays in its frame: a variable is known where it was made, and a statement runs in its own function. And a value
        // does not go into a box that makes it.
        const makes = (giver, id, taker) => !giver.outputs.find((pin) => pin.id === id)?.variable && giver.start <= taker.start && taker.end <= giver.end;
        const all = this.parts.find((part) => part.graph.nodes.includes(from.node)).graph.nodes;
        // A variable is known after the line that makes it, and inside the loop or the function that gives it.
        const known = (giver, id, taker) => { const name = giver.outputs.find((pin) => pin.id === id)?.variable; return !name || all.some((node) => node.outputs.some((pin) => pin.variable === name) && (node.end <= taker.start || node.role === "start" || (node.icon === "loop" && node.start <= taker.start && taker.end <= node.end))); };
        for (const node of all) {
            if (node === from.node) continue;
            if (from.run) {
                if (from.side === "out" && node.runs) out.push({ node, id: "run", fits: true });
                if (from.side === "in") for (const exit of node.exits) out.push({ node, id: exit.id, fits: true });
            } else for (const pin of from.side === "out" ? node.inputs : node.outputs) if (from.side === "out" ? !makes(from.node, from.id, node) : !makes(node, pin.id, from.node)) out.push({ node, id: pin.id, fits: from.side === "out" ? fits(own, pin.type) && known(from.node, from.id, node) : fits(pin.type, own) && known(node, pin.id, from.node) });
        }
        return out;
    }
    pullFrom(from) {
        this.held = { from, goals: this.goals(from), to: null };
        this.element.classList.add("pulls");
        this.live.setAttribute("class", `live${from.run ? " run" : ""}`);
        this.live.style.setProperty("--ink", from.run ? "" : inkOf([...from.node.outputs, ...from.node.inputs].find((pin) => pin.id === from.id)?.type));
        for (const goal of this.held.goals) if (goal.fits) this.pinOf(goal)?.classList.add("can");
    }
    pinOf({ node, id }) { return this.items.get(node.id)?.querySelector(`.t-pin[data-pin="${CSS.escape(id)}"]`); }
    pullTo(at) {
        const { held } = this;
        if (!held) return;
        const under = this.nodeUnder(at);
        let best = null, least = Infinity;
        for (const goal of held.goals) {
            const pin = pinAt(goal.node, goal.id), far = under === goal.node ? abs(pin.y - at.y) * .6 + (goal.fits ? 0 : 9) : hypot(pin.x - at.x, pin.y - at.y);
            if ((under === goal.node || far < NEAR) && far < least) { best = goal; least = far; }
        }
        if (held.to !== best) { if (held.to) this.pinOf(held.to)?.classList.remove("meets"); held.to = best; if (best) this.pinOf(best)?.classList.add("meets"); }
        const start = pinAt(held.from.node, held.from.id), end = best ? pinAt(best.node, best.id) : at, [a, b] = held.from.side === "out" ? [start, end] : [end, start], reach = max(26, min(110, abs(b.x - a.x) * .5 + abs(b.y - a.y) * .1));
        this.live.setAttribute("d", `M${a.x},${a.y}C${a.x + reach},${a.y} ${b.x - reach},${b.y} ${b.x},${b.y}`);
    }
    drop() {
        this.held = null;
        this.element.classList.remove("pulls");
        this.live.setAttribute("d", "");
        for (const pin of this.element.querySelectorAll(".t-pin.can, .t-pin.meets")) pin.classList.remove("can", "meets");
    }
}
