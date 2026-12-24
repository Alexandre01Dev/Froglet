// What an agent proposes, before anybody keeps it: the graph as it would be, the new boxes in dashed ink, and the lines that
// would be written. Kept, the dashed ink becomes plain. Not kept, the boxes go, and the file never changed.
import { Board } from "./board.js";
import { h } from "./dom.js";
import { proposal } from "./examples.js";
import { graphOf, nameNodes, readProject } from "./graph.js";
import { colours } from "./parse.js";

/** A piece of code with its colours. */
export function coloured(text) {
    const out = [];
    let at = 0;
    for (const { start, end, colour } of colours(text)) { out.push(text.slice(at, start), h("span", { class: `c-${colour}` }, text.slice(start, end))); at = end; }
    return [...out, text.slice(at)];
}

export class Trial {
    constructor(element, say) {
        const { file, before, after } = proposal();
        Object.assign(this, { element, say, file, before, after });
        // The lines that are new, whole: the smallest change may begin in the middle of one.
        const old = before.split("\n"), lines = after.split("\n"), first = lines.findIndex((line, i) => line !== old[i]);
        this.count = lines.length - old.length;
        this.range = { start: lines.slice(0, first).join("\n").length + 1, end: lines.slice(0, first + this.count).join("\n").length + 1 };
        const margin = Math.min(...lines.slice(first - 1, first + this.count).map((line) => /^ */.exec(line)[0].length)), row = (line, fresh) => h("span", { class: fresh ? "slip-new" : "slip-old" }, coloured(line.slice(margin)), "\n");
        const board = h("div", { class: "board trial-board", "data-high": "own", role: "img", "aria-label": say.board });
        this.slip = h("pre", { class: "slip-code" }, h("code", {}, row(lines[first - 1], false), ...lines.slice(first, first + this.count).map((line) => row(line, true))));
        this.told = h("p", { class: "slip-told", "aria-live": "polite" }, say.proposes);
        this.does = h("div", { class: "slip-do" });
        element.replaceChildren(h("p", { class: "asked" }, say.asked), h("div", { class: "trial-card" }, board, h("div", { class: "slip" }, h("div", {}, this.told, this.slip), this.does)));
        this.board = new Board(board, { say, root: element, begins: true });
        this.state("proposed", false);
    }
    graph(text, trial) {
        const graph = graphOf(readProject({ [this.file]: text }), this.file), { range } = this, shift = this.after.length - this.before.length;
        // A letter of the other text, in this one: what stands under the new lines moved with them.
        const moved = (at) => (this.drawn === text ? at : text === this.after ? (at >= range.start ? at + shift : at) : at >= range.end ? at - shift : at >= range.start ? -1 : at);
        nameNodes(graph, this.last, this.last ? moved : (at) => at);
        this.drawn = text;
        this.last = graph;
        if (trial) {
            for (const node of graph.nodes) node.trial = node.start >= range.start && node.end <= range.end;
            for (const wire of graph.wires) wire.trial = wire.from.trial || wire.to.trial;
        }
        return graph;
    }
    state(name, animate = true) {
        const { say, element } = this, button = (word, next, strong) => h("button", { type: "button", class: strong ? "strong" : "", onclick: () => { this.state(next); this.does.querySelector("button")?.focus({ preventScroll: true }); } }, say[word]);
        element.dataset.state = name;
        this.board.show([{ key: "trial", graph: this.graph(name === "left" ? this.before : this.after, name === "proposed"), label: "" }], { animate });
        this.told.textContent = name === "proposed" ? say.proposes : name === "kept" ? say.kept.replace("[count]", this.count) : say.left;
        this.does.replaceChildren(...(name === "proposed" ? [button("keep", "kept", true), button("notThis", "left")] : [button("again", "proposed")]));
    }
}
