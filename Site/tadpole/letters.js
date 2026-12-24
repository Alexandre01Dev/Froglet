// The file, letter by letter, and three of its boxes hanging beside their lines. What a box writes changes the letters it must:
// the old ones drop, the new ones hop in, and all the others stay where their author put them, odd spaces included.
import { Board } from "./board.js";
import { check, ready } from "./compiler.js";
import { calm, h } from "./dom.js";
import { apply, between, sign, write } from "./edits.js";
import { careful } from "./examples.js";
import { graphOf, nameNodes, readProject } from "./graph.js";
import { colours } from "./parse.js";

const FILE = "dive.flet";
// Where the boxes hang, beside the page or, on a phone, under it.
const BESIDE = [[24, 2], [268, 84], [24, 136]], UNDER = [[-10, -14], [200, -14], [-10, 74]], SMALL = .84;

export class Letters {
    constructor(element, say) {
        Object.assign(this, { element, say, text: careful()[FILE], glyphs: [], graphs: null, moved: (at) => at });
        this.page = h("div", { class: "letters-page", role: "img" });
        this.links = h("svg", { class: "letters-links", "aria-hidden": "true" });
        this.said = h("p", { class: "letters-said", "aria-live": "polite" });
        const board = h("div", { class: "board letters-board", role: "group", "aria-label": say.board });
        element.replaceChildren(h("div", { class: "letters-sheet" }, this.page, this.links, board), this.said);
        const none = () => {};
        this.board = new Board(board, { say, root: element, fixed: true, on: {
            write: (node, pin, text) => this.change(write(FILE, node, pin, text)), sign: (node, text) => this.change(sign(FILE, node, text)),
            join: none, loose: none, pin: (from) => { const { node, id } = from; if (node.inputs.some((pin) => pin.id === id && !pin.variable && !pin.wired)) this.board.edit(node, id); }, open: none, pick: none, hover: (node) => this.shine(node), remove: none, rename: none, add: none,
        } });
        this.board.free = true;
        this.write([{ start: 0, end: 0, text: this.text }], false);
        this.draw();
        let width = element.clientWidth;
        new ResizeObserver(() => { if (element.clientWidth !== width) { width = element.clientWidth; this.draw(); } }).observe(element);
    }
    /** The three boxes: the line that sets far, the comparison, and the call. */
    draw() {
        const project = readProject({ [FILE]: this.text }), fun = nameNodes(graphOf(project, FILE, "dive"), this.graphs?.fun, this.moved), main = nameNodes(graphOf(project, FILE, null), this.graphs?.main, this.moved);
        const nodes = [fun.nodes.find((node) => node.role === "variable"), fun.nodes.find((node) => node.sign), main.nodes.find((node) => node.calls)].filter(Boolean), under = this.element.clientWidth < 860, places = under ? UNDER : BESIDE;
        this.graphs = { fun, main };
        this.board.look({ x: 0, y: 0, k: under ? SMALL : 1 });
        const most = under ? this.element.clientWidth / SMALL - 220 : Infinity; // the box on the right stays in the sheet
        nodes.forEach((node, i) => { this.board.moved.set(node.id, { x: Math.min(places[i][0], most), y: places[i][1] }); });
        this.board.show([{ key: "hung", graph: { file: FILE, name: "dive", nodes, wires: [], flow: nodes.filter((node) => node.letter === "s").map((node) => ({ node, branches: [] })), begin: null }, label: "" }], { animate: false });
        this.nodes = nodes;
        // A thread from the end of each line to its box.
        const own = this.links.getBoundingClientRect(), page = this.page.getBoundingClientRect(), style = getComputedStyle(this.page), high = parseFloat(style.lineHeight), one = parseFloat(style.fontSize) * .6, lines = this.text.split("\n");
        this.links.replaceChildren(...(under ? [] : nodes.map((node) => {
            const line = this.text.slice(0, node.start).split("\n").length - 1, a = { x: page.left - own.left + parseFloat(style.paddingLeft) + lines[line].length * one + 8, y: page.top - own.top + parseFloat(style.paddingTop) + (line + .5) * high }, p = this.board.onScreen({ x: node.x, y: node.y + node.head / 2 }), b = { x: p.x - own.left - 3, y: p.y - own.top }, reach = Math.max(18, (b.x - a.x) * .5);
            return h("path", { d: `M${a.x},${a.y}C${a.x + reach},${a.y} ${b.x - reach},${b.y} ${b.x},${b.y}`, "data-id": node.id });
        })));
    }
    async change(edit) {
        if (!edit) return;
        const { text, moved } = apply(this.text, edit.ops);
        if (ready()) {
            const answer = await check({ [FILE]: text }, FILE).catch(() => null);
            if (answer?.problems?.length > 0) { this.said.replaceChildren(h("b", {}, `${this.say.refused}.`), ` ${answer.problems[0].message}`); return; }
        }
        this.said.textContent = "";
        // The smallest change: a letter that is the same on both sides stays.
        const ops = between(this.text, text);
        this.write(ops, true);
        Object.assign(this, { text, moved });
        this.draw();
    }
    /** Every letter is an element, at its line and its column. */
    write(ops, hops) {
        for (const { start, end, text } of [...ops].reverse()) {
            const fresh = [...text].map((letter) => ({ letter, element: h("span", {}, letter === " " ? "\u00b7" : letter) }));
            const gone = this.glyphs.splice(start, end - start, ...fresh);
            for (const [i, { element, letter }] of gone.entries()) { if (letter === "\n" || !hops || calm.matches) { element.remove(); continue; } element.classList.add("drops"); element.style.animationDelay = `${i * 40}ms`; setTimeout(() => element.remove(), 700 + i * 40); }
            fresh.forEach(({ element, letter }, i) => { if (letter === "\n") return; if (hops) { element.classList.add("hops"); element.style.animationDelay = `${120 + i * 60}ms`; setTimeout(() => element.classList.remove("hops"), 3200); } this.page.append(element); });
        }
        const text = this.glyphs.map((one) => one.letter).join(""), ink = colours(text);
        let line = 0, column = 0;
        this.glyphs.forEach(({ letter, element }, i) => {
            if (letter === "\n") { line++; column = 0; return; }
            const colour = ink.find((one) => one.start <= i && i < one.end)?.colour ?? "p";
            element.style.setProperty("--column", column);
            element.style.setProperty("--row", line);
            element.dataset.ink = letter === " " ? "space" : colour;
            column++;
        });
        this.page.style.setProperty("--rows", text.trimEnd().split("\n").length);
        this.page.setAttribute("aria-label", text);
    }
    /** The letters of a box, when the hand is over it. */
    shine(node) {
        this.glyphs.forEach(({ element }, i) => element.classList.toggle("shines", Boolean(node) && i >= node.start && i < node.end));
        for (const path of this.links.children) path.classList.toggle("shines", path.dataset.id === node?.id);
    }
}
