// The stage: one program, as nodes and as code, and whatever a reader does with either. A gesture on the graph becomes the
// smallest edit of the text; the compiler reads it before it is written; the graph is then read again from the text, which
// is the only truth. A tadpole carries each change from one side to the other.
import { Board } from "./board.js";
import { ask, check, follow, fromHome, load, pageOf, ready, run } from "./compiler.js";
import { calm, closeMenu, h, icon, menu, wait } from "./dom.js";
import { apply, between, insert, move, remove, rename, seenAt, sign, spotBefore, spotOf, toolbox, write } from "./edits.js";
import { examples } from "./examples.js";
import { functionAt, graphOf, nameNodes, nodeAt, readProject } from "./graph.js";
import { Paper } from "./paper.js";
import { RUNS } from "./runs.js";
import { swim, tadpole } from "./swimmer.js";
import { MARK, marked, stepsOf, walk } from "./walk.js";
import { endOfLine } from "./parse.js";

/** Puts names in a sentence: fill("Line [line] changed", { line: 3 }). */
export const fill = (text, values) => text.replace(/\[(\w+)\]/g, (whole, name) => values[name] ?? whole);
const label = (say, word, name) => fill(say[word], { name });

export class Stage {
    constructor(element, say) {
        Object.assign(this, { element, say, conductor: null, list: examples(say), problems: [], history: [], future: [], drawn: {}, turn: 0, playing: null });
        this.build();
        this.open(this.list[0].id, { first: true });
        // The compiler comes when somebody is here: with the first gesture, or a moment after the stage is in sight.
        const bring = () => load().then(() => this.evaluate()).catch(() => {});
        for (const type of ["pointerenter", "focusin", "touchstart"]) element.addEventListener(type, bring, { once: true, passive: true });
        const seen = new IntersectionObserver(([one]) => {
            if (!one.isIntersecting) return;
            seen.disconnect();
            const idle = window.requestIdleCallback ?? ((f) => setTimeout(f, 200));
            if (!navigator.connection?.saveData) setTimeout(() => idle(bring), 1800);
            // The one moment of this page that nobody asked for: the program runs once under the reader's eyes.
            if (!calm.matches) setTimeout(() => { if (!this.touched && document.visibilityState === "visible") this.play({ quiet: true }); }, 900);
        }, { threshold: .35 });
        seen.observe(element);
    }

    // ---- what the stage is made of
    build() {
        const { say } = this;
        this.fish = h("svg", { class: "choose-fish", "aria-hidden": "true" });
        this.choices = this.list.map((one) => h("button", { type: "button", class: "choice-name", "data-example": one.id, onclick: () => this.open(one.id) }, h("i", { class: "choice-pin" }), h("span", {}, say[one.id])));
        const choose = h("div", { class: "choose", role: "group", "aria-label": say.examples }, h("div", { class: "choose-line" }), ...this.choices, this.fish);
        this.choose = choose;
        this.wish = h("p", { class: "wish" });
        this.showMe = h("button", { type: "button", class: "show-me", onclick: () => this.demo() }, say.showMe);
        const board = h("div", { class: "board", role: "group", "aria-label": say.board }), paper = h("div", { class: "paper" });
        const tool = (name, action) => h("button", { type: "button", class: "tool", onclick: action }, icon(name === "add" ? "plus" : name), h("span", {}, say[name]));
        this.tools = { undo: tool("undo", () => this.undo()), redo: tool("redo", () => this.redo()), add: tool("add", (event) => this.add(event.currentTarget.getBoundingClientRect())), tidy: tool("tidy", () => this.board.tidy()) };
        this.told = h("p", { class: "told", "aria-live": "polite" });
        this.graph = h("div", { class: "graph" }, board, h("div", { class: "tools" }, ...Object.values(this.tools)), this.told);
        this.water = h("svg", { class: "over-all", "aria-hidden": "true" });
        this.panels = h("div", { class: "panels" }, this.graph, paper, this.water);
        this.element.replaceChildren(choose, h("div", { class: "wish-row" }, this.wish, this.showMe), this.panels);
        const act = (f) => (...values) => { this.touch(); f(...values); };
        this.board = new Board(board, { say, root: this.panels, grows: true, most: 1.3, begins: true, on: {
            write: act((node, pin, text) => this.commit(write(this.fileOf(node), node, pin, text), { node, pin: pin.id })),
            sign: act((node, text) => this.commit(sign(this.fileOf(node), node, text), { node, pin: node.inputs[0].id })),
            join: act((from, to) => this.join(from, to)), loose: act((from, place) => this.loose(from, place)), pin: act((from, place) => this.loose(from, place, true)),
            open: act((node) => this.see(node.calls.file, node.calls.name, node)), pick: act((node) => this.pick(node)), hover: (node) => this.hover(node),
            remove: act((node) => this.remove(node)), rename: act((node, name) => this.rename(node, name)), add: act((place) => this.add(place)),
        } });
        this.paper = new Paper(paper, { say, ask: (what, file, at) => ask(what, this.files, file, at), choices: () => fromHome("completion.js"), on: {
            type: act((file, text) => this.type(file, text)), caret: act((file, at) => this.caret(file, at)), tab: act((file) => this.tab(file)), run: () => { const was = this.playing; this.touch(); if (!was) this.play(); },
        } });
        // Undo by the keyboard, also when the mouse was here last and nothing has the focus.
        let here = false;
        document.addEventListener("pointerdown", (event) => { here = this.element.contains(event.target); }, true);
        document.addEventListener("keydown", (event) => {
            const key = event.key.toLowerCase();
            if (!(event.metaKey || event.ctrlKey) || event.altKey || (key !== "z" && key !== "y") || event.target.matches("input") || !(this.element.contains(event.target) || (here && event.target === document.body))) return;
            event.preventDefault();
            if (key === "y" || event.shiftKey) this.redo(); else this.undo();
        });
    }
    /** The frog comes on the wire of the examples (frog.js); on a narrow page there is no wire, and it stands on the graph. */
    lead(drawing, frog) {
        const narrow = matchMedia("(max-width: 900px)"), put = () => (narrow.matches ? this.panels : this.choose).append(drawing);
        this.conductor = frog;
        narrow.addEventListener("change", put);
        put();
    }
    /** A reader took the stage: what was playing by itself stops. */
    touch() { this.touched = true; this.unhint(); this.halt(); }
    /** Stops a run that is being shown: the end of it is there at once. */
    halt() {
        if (!this.playing) return;
        this.playing.abort();
        this.settle();
    }
    /** What is shown once a run is over: the way it took, and all it printed. */
    settle() {
        const { board, paper } = this;
        this.playing = null;
        board.element.classList.remove("runs");
        paper.running(false);
        paper.light("now", []);
        this.conductor?.leads(false);
        board.mark({ now: null, path: this.walked?.path ?? null, wrong: this.wrongPlace() });
        if (this.steps?.files === this.files) this.printed(this.steps.steps.filter((step) => step.kind === "print").map((step) => step.print), this.steps.problem);
    }
    tell(text, code = "") { this.told.replaceChildren(text, code ? h("code", {}, code) : ""); }

    // ---- a program
    open(id, { first = false } = {}) {
        const example = this.list.find((one) => one.id === id), before = this.choices.findIndex((one) => one.getAttribute("aria-pressed") === "true");
        this.halt();
        this.uncard();
        closeMenu();
        Object.assign(this, { example, files: { ...example.files }, shown: null, history: [], future: [], problems: [], graphs: null, drawn: {}, exact: null, touched: !first && this.touched, doubt: null, lastTyped: 0 });
        this.board.moved.clear();
        this.board.broken.clear();
        this.board.free = false;
        this.board.tall = 0;
        this.board.picked = this.board.wrong = null;
        this.board.clearWorths();
        this.choices.forEach((one) => one.setAttribute("aria-pressed", String(one.dataset.example === id)));
        this.moveFish(before);
        // What stands between two ` is a name of the program.
        this.wish.replaceChildren(...this.say[`wish${id[0].toUpperCase()}${id.slice(1)}`].split("`").map((part, i) => (i % 2 ? h("code", {}, part) : part)));
        this.steps = { files: this.files, steps: this.recorded(example) };
        this.render({ animate: false });
        this.paper.lights.clear();
        this.paper.show(this.files, example.entry);
        this.paper.mistakes([], () => null);
        this.paper.rows = 2;
        this.paper.printed(example.prints);
        this.tell("");
        this.buttons();
        this.hint();
        if (ready()) this.evaluate();
    }
    /** The run of a program nobody changed yet, as frog did it (runs.js): the way is drawn before the compiler is here. */
    recorded(example) {
        const { places } = marked(readProject(example.files));
        return stepsOf(RUNS[example.id].map((one) => (typeof one === "string" ? one : `${MARK}${one.join(" ")}`)), places);
    }
    /** The tadpole of the list swims to the name that was chosen. */
    moveFish(before) {
        const i = this.choices.findIndex((one) => one.getAttribute("aria-pressed") === "true"), pin = (n) => { const box = this.choices[n].firstElementChild.getBoundingClientRect(), own = this.choose.getBoundingClientRect(); return { x: box.left - own.left + box.width / 2, y: box.top - own.top + box.height / 2 }; };
        this.swims?.abort();
        this.swims = new AbortController();
        this.rests ??= tadpole(this.fish, .66);
        const to = pin(i), rest = () => this.rests.put(to.x + 1, to.y, 0, 0, .8);
        if (before < 0 || before === i || calm.matches) return rest();
        const from = pin(before), dip = Math.abs(to.y - from.y) < 4 ? 0 : 14;
        swim(this.fish, `M${from.x},${from.y}C${(from.x * 2 + to.x) / 3},${from.y + dip} ${(from.x + to.x * 2) / 3},${to.y - dip} ${to.x},${to.y}`, { fish: this.rests, speed: 520, signal: this.swims.signal }).then((whole) => whole && rest());
    }

    // ---- from the text to the graph
    /** Reads the text again and draws it. A text that is not finished keeps the graph of before, which waits. */
    render({ animate = true } = {}) {
        let project;
        try { project = readProject(this.files); } catch (error) {
            if (error.at === undefined) throw error;
            this.board.element.classList.add("waits");
            this.tell(this.say.waits);
            return false;
        }
        if (this.board.element.classList.contains("waits")) this.tell("");
        this.board.element.classList.remove("waits");
        this.project = project;
        // Where a letter of the drawn text stands now: a node keeps its name, and moves instead of being drawn again.
        const moved = (file) => { const old = this.drawn[file], now = this.files[file]; return old === undefined || old === now ? (at) => at : apply(old, this.exact?.file === file ? this.exact.ops : between(old, now)).moved; };
        const begin = this.graphs?.fun?.begin, { entry } = this.example;
        if (this.shown && !project.files[this.shown.file]?.items.some((item) => item.kind === "fun" && item.own.name === this.shown.name)) {
            // The function that is open has another name now, or is gone.
            const at = begin ? moved(this.shown.file)(begin.at) : null, next = project.files[this.shown.file]?.items.find((item) => item.kind === "fun" && item.own.start === at);
            this.shown = next ? { file: this.shown.file, name: next.own.name } : null;
        }
        const main = nameNodes(graphOf(project, entry, null), this.graphs?.main, moved(entry));
        const fun = this.shown ? nameNodes(graphOf(project, this.shown.file, this.shown.name), this.graphs?.fun?.file === this.shown.file && (this.graphs.fun.name === this.shown.name || this.graphs.fun.begin?.at !== undefined) ? this.graphs.fun : null, moved(this.shown.file)) : null;
        this.graphs = { main, fun };
        this.drawn = { ...this.files };
        this.exact = null;
        const parts = [];
        if (main.nodes.length > 0) parts.push({ key: "main", graph: main, label: h("span", {}, this.say.program) });
        if (fun) parts.push({ key: "fun", graph: fun, label: this.functionName() });
        if (parts.length === 0) this.tell(this.say.none);
        this.wayOfSteps();
        this.board.show(parts, { animate });
        return true;
    }
    /** The name over the boxes of a function: the others are one click away, and so is the program alone. */
    functionName() {
        const all = [...this.project.functions.values()], { name } = this.shown, leave = this.graphs.main.nodes.length > 0 ? h("button", { type: "button", class: "shut", "data-key": "shut", "aria-label": fill(this.say.shut, { name }), title: fill(this.say.shut, { name }), onclick: () => this.shut() }, icon("close")) : null;
        if (all.length < 2) return h("span", {}, `${this.say.function} `, h("code", {}, name), leave);
        return h("span", {}, `${this.say.function} `, h("button", { type: "button", class: "which", "data-key": "which", "aria-haspopup": "listbox", title: this.say.otherFunctions, onclick: (event) => menu({
            root: this.panels, place: event.currentTarget.getBoundingClientRect(), label: this.say.otherFunctions,
            items: all.map((one) => ({ title: one.name, mono: true, code: Object.keys(this.files).length > 1 ? one.file : "", current: one.name === name, act: () => { this.touch(); this.see(one.file, one.name); } })),
        }) }, name, icon("down")), leave);
    }
    /** What ran, on the graphs as they are drawn now. */
    wayOfSteps() {
        const { main, fun } = this.graphs, known = this.steps?.files === this.files && this.steps.steps;
        this.walked = known ? walk(this.steps.steps, fun ? [main, fun] : [main]) : null;
        this.board.path = this.walked?.path ?? null;
    }
    graphWith(node) { return this.graphs.fun?.nodes.includes(node) ? this.graphs.fun : this.graphs.main; }
    fileOf(node) { return this.graphWith(node).file; }

    // ---- from a gesture to the text
    /** Writes an edit, when the compiler agrees. `node` and `pin` say where the hand was: the tadpole leaves from there. */
    async commit(edit, { node = null, pin = null, from = null, words = "", force = false } = {}) {
        this.uncard();
        this.board.drop();
        if (!edit) return false;
        if (edit.taken) { this.card({ text: label(this.say, "taken", edit.taken), node }); return false; }
        const before = this.files, result = apply(before[edit.file], edit.ops), files = { ...before, [edit.file]: result.text };
        let answer;
        if (!force) {
            // The compiler first. When it is still on its way, the change is written, and taken back if it is refused.
            this.element.classList.add("reads");
            answer = await Promise.race([check(files, this.example.entry).catch(() => undefined), wait(ready() ? 5000 : 1500)]);
            this.element.classList.remove("reads");
            if (this.files !== before) return false;
            const added = this.added(answer);
            if (added.length > 0) { this.refuse({ edit, problem: added[0], node, pin, from }); return false; }
        }
        const start = node && this.board.items.has(node.id) ? this.board.pinOnScreen(node, pin ?? (node.pins.run ? "run" : Object.keys(node.pins)[0])) : null;
        this.keep();
        this.files = files;
        this.exact = edit;
        this.doubt = !force && answer === undefined ? { files, before, edit, node, pin, from } : null;
        this.render();
        this.paper.show(files, edit.file);
        this.shows(edit.file, result.ranges, words, start);
        this.evaluate(answer);
        return true;
    }
    added(answer) { return answer?.problems?.filter((one) => !this.problems.some((old) => old.code === one.code && old.message === one.message)) ?? []; }
    /** The place that changed is lit in the code, once the tadpole is there. */
    shows(file, ranges, words, start = null) {
        const { paper, say } = this, first = ranges[0];
        clearTimeout(this.dims);
        if (!first) { paper.light("new", []); this.tell(words); return; }
        paper.reveal(first.start);
        const lines = [...new Set(ranges.flatMap(({ start: a, end: b }) => { const from = paper.lineOf(a).line + 1; return Array.from({ length: paper.lineOf(b).line + 2 - from }, (_, i) => from + i); }))], last = lines.at(-1), many = lines.length > 1, apart = last - lines[0] >= lines.length;
        const arrive = () => { paper.light("new", ranges, file); this.dims = setTimeout(() => paper.light("new", []), 2800); };
        this.tell(fill(words || (apart ? say.changedApart : many ? say.changedLines : say.changed), { line: apart ? lines.slice(0, -1).join(", ") : lines[0], last }), many ? "" : this.files[file].split("\n")[last - 1].trim());
        if (!start) { arrive(); return; }
        const goal = paper.place(first.start);
        this.carry(start, { x: goal.left - 4, y: (goal.top + goal.bottom) / 2 }).then(arrive);
    }
    /** From a place of the window to another, over the two panels. */
    carry(from, to) {
        const box = this.water.getBoundingClientRect(), a = { x: from.x - box.left, y: from.y - box.top }, b = { x: to.x - box.left, y: Math.max(8, Math.min(box.height - 8, to.y - box.top)) }, dx = b.x - a.x;
        const d = Math.abs(dx) > 120 ? `M${a.x},${a.y}C${a.x + dx * .35},${a.y - 46} ${b.x - dx * .3},${b.y} ${b.x},${b.y}` : `M${a.x},${a.y}C${a.x + 90},${a.y + 40} ${b.x - 60},${b.y - 90} ${b.x},${b.y}`;
        return swim(this.water, d, { speed: 1150, size: .8 });
    }
    keep() { this.history.push({ files: this.files, shown: this.shown, file: this.paper.file }); this.future = []; this.lastTyped = 0; this.buttons(); }
    goBack(from, to) {
        const state = from.pop();
        if (!state) return;
        this.touch();
        this.uncard();
        closeMenu();
        const now = this.files;
        to.push({ files: this.files, shown: this.shown, file: this.paper.file });
        Object.assign(this, { files: state.files, shown: state.shown, doubt: null });
        this.render();
        const file = Object.keys(this.files).find((name) => this.files[name] !== now[name]) ?? state.file;
        this.paper.show(this.files, file);
        this.shows(file, apply(now[file], between(now[file], this.files[file])).ranges, this.say.undone);
        this.buttons();
        this.lastTyped = 0;
        this.evaluate();
    }
    undo() { this.goBack(this.history, this.future); }
    redo() { this.goBack(this.future, this.history); }
    buttons() { this.tools.undo.disabled = this.history.length === 0; this.tools.redo.disabled = this.future.length === 0; }

    // ---- what the compiler refuses
    /** The change is not written: a card says why, beside the pin, and the wire that was pulled stays in sight. */
    refuse({ edit, problem, node, pin, from }) {
        const text = [h("span", {}, label(this.say, "line", "").replace("[line]", problem.line), " "), problem.message];
        if (from) { this.board.pullFrom(from); this.board.pullTo({ x: node.goal.x + node.pins[pin].x, y: node.goal.y + node.pins[pin].y }); this.board.element.classList.remove("pulls"); this.board.live.classList.add("refused"); for (const other of this.board.element.querySelectorAll(".can")) other.classList.remove("can"); }
        this.board.mark({ wrong: node ? { node: node.id } : null });
        this.conductor?.oops();
        this.card({ text, code: problem.code, node, pin, title: this.say.refused, anyway: () => this.commit(edit, { node, pin, force: true }) });
        this.paper.light("new", []);
    }
    card({ text, code = "", node, pin = null, title = "", anyway = null }) {
        this.uncard();
        const { say } = this, about = h("p", {}, text), leave = h("button", { type: "button", class: "leave", onclick: () => this.uncard() }, say.leave);
        const card = h("div", { class: "card", role: "alertdialog", "aria-label": title || say.refused }, h("b", {}, title || say.refused), about, h("div", { class: "card-do" }, leave, anyway ? h("button", { type: "button", class: "anyway", onclick: () => { this.uncard(); anyway(); } }, say.anyway) : null));
        if (code) pageOf(code).then((address) => about.append(" ", address ? h("a", { href: address }, code) : h("code", {}, code)));
        this.graph.append(card);
        // The card stands under the box it is about. When there is no room, the drawing goes up a little, and comes back after:
        // never so far that the box leaves the board. On a small board the card stands over the buttons.
        const { board } = this, { view } = board, own = this.graph.getBoundingClientRect(), known = node && board.items.has(node.id), spot = known ? board.onScreen({ x: node.goal.x, y: node.goal.y + node.h }) : { x: own.left + 20, y: own.top + 80 };
        const wide = card.offsetWidth, top = spot.y - own.top + 14, high = known ? board.onScreen({ x: node.goal.x, y: node.goal.y }).y - own.top - 12 : 0, up = Math.max(0, Math.min(high, top + card.offsetHeight + 10 - board.element.clientHeight));
        if (up > 0) board.look({ ...view, y: view.y - up }, true);
        card.style.left = `${Math.max(10, Math.min(own.width - wide - 10, spot.x - own.left - 12))}px`;
        card.style.top = `${Math.max(10, top - up)}px`;
        card.addEventListener("keydown", (event) => { if (event.key === "Escape") { event.stopPropagation(); this.uncard(); } });
        this.carded = { card, before: document.activeElement, back: up > 0 ? view : null };
        leave.focus({ preventScroll: true });
    }
    uncard() {
        if (!this.carded) return;
        const { card, before, back } = this.carded;
        this.carded = null;
        card.remove();
        if (back) this.board.look(back, true);
        this.board.live.classList.remove("refused");
        this.board.drop();
        this.board.mark({ wrong: this.wrongPlace() });
        if (before?.isConnected) before.focus({ preventScroll: true });
    }
    /** The pin a mistake of the text is about, on the graph. */
    wrongPlace() {
        for (const one of this.problems) for (const graph of [this.graphs.main, this.graphs.fun]) {
            // The boxes of a text that is not finished are the ones of before: nothing is marked on them.
            if (!graph || graph.file !== one.file || this.drawn[one.file] !== this.files[one.file]) continue;
            const at = this.files[one.file].split("\n").slice(0, one.line - 1).reduce((sum, line) => sum + line.length + 1, 0) + one.column - 1;
            let found = null;
            for (const node of graph.nodes) for (const pin of node.inputs) if (pin.start <= at && at <= pin.end && (!found || pin.end - pin.start < found.pin.end - found.pin.start)) found = { node, pin };
            const node = found?.node ?? nodeAt(graph, at);
            if (node && node.role !== "start") return { node: node.id, wire: found ? graph.wires.find((wire) => wire.to === found.node && wire.into === found.pin.id)?.id : null };
        }
        return null;
    }

    // ---- what the program does
    /** Asks the compiler about the program as it is now: its mistakes, or what it prints and the way it takes. */
    async evaluate(known) {
        const turn = ++this.turn, { files, example } = this, late = () => turn !== this.turn || files !== this.files;
        let answer = known;
        try { answer ??= await check(files, example.entry); } catch { if (!late()) this.paper.printed([this.say.noCompiler], "says"); return; }
        if (late() || !answer) return;
        if (this.doubt?.files === files) {
            const { doubt } = this, added = this.added(answer);
            this.doubt = null;
            if (added.length > 0) {
                // It was written before the compiler was here, and the compiler says no.
                this.goBack(this.history, []);
                this.refuse({ ...doubt, problem: added[0], node: this.board.node(doubt.node?.id), from: doubt.from && { ...doubt.from, node: this.board.node(doubt.from.node.id) } });
                return;
            }
        }
        this.problems = answer.problems;
        this.paper.mistakes(answer.problems, (code) => { const link = h("a", {}, code); pageOf(code).then((address) => address && link.setAttribute("href", address)); return link; });
        if (!this.carded) this.board.mark({ wrong: this.wrongPlace() });
        if (!answer.ok) { this.steps = null; this.board.clearWorths(); this.board.mark({ path: null }); this.paper.printed([this.say.notRun], "says"); return; }
        const told = await follow(files, example.entry).catch(() => null);
        if (late()) return;
        const { lines, problem } = told ? { lines: told.steps.filter((step) => step.kind === "print").map((step) => step.print), problem: told.problem } : await run(answer.module);
        if (late()) return;
        this.steps = told ? { files, steps: told.steps.slice(0, 600), problem } : null;
        if (this.playing) return;
        this.board.clearWorths();
        this.wayOfSteps();
        this.board.mark({ path: this.walked?.path ?? null });
        this.printed(lines, problem);
    }
    printed(lines, problem = null) {
        const shown = lines.slice(0, 60);
        if (lines.length > 60) shown.push("…");
        if (problem) shown.push(problem.code === "FLET5001" ? this.say.stopped : problem.message);
        this.paper.printed(shown.length > 0 ? shown : [this.say.silent], shown.length > 0 ? "" : "says");
    }
    /** Runs it under the reader's eyes: the tadpole swims from node to node, the lines light up and the words come out. */
    async play({ quiet = false } = {}) {
        if (this.playing) return;
        const { board, paper, files } = this;
        this.uncard();
        if (this.steps?.files !== files) {
            if (!ready()) paper.printed([this.say.comes], "says");
            await this.evaluate();
        }
        if (!this.walked || this.walked.moves.length === 0 || this.playing || this.files !== files) return;
        const control = this.playing = new AbortController(), { signal } = control, { moves } = this.walked, seen = { nodes: new Set(), wires: new Set() }, lines = [];
        if (!quiet) paper.running(true);
        this.conductor?.leads(true);
        board.clearWorths();
        board.mark({ path: seen, wrong: null });
        paper.light("new", []);
        paper.printed([]);
        // Each turn of a loop is quicker than the one before, and a long run goes to its end after a while.
        const turns = new Map(), stop = performance.now() + 11000;
        let pace = 1;
        const rest = (part) => wait(230 * part / pace);
        const fish = tadpole(this.water, .8), own = this.water.getBoundingClientRect(), first = board.start(), over = () => signal.aborted, mark = (what) => { if (!over()) board.mark(what); };
        fish.element.style.opacity = 0;
        board.element.classList.add("runs");
        let here = null;
        if (first) { const from = board.onScreen(first); here = { x: from.x - own.left, y: from.y - own.top }; }
        const at = (node, id) => { const box = this.water.getBoundingClientRect(), p = board.pinOnScreen(node, id); return { x: p.x - box.left, y: p.y - box.top }; };
        const goes = async (d) => { if (over()) return; fish.element.style.opacity = 1; await swim(this.water, d, { fish, speed: 430 * pace, least: .16 / pace, signal, ease: false, onmove: (x, y) => (here = { x, y }) }); };
        const hop = async (to, bend = 18) => { if (here && Math.hypot(here.x - to.x, here.y - to.y) > 3) await goes(`M${here.x},${here.y}C${here.x + bend},${here.y} ${to.x - bend},${to.y} ${to.x},${to.y}`); here = to; };
        const along = async (way) => {
            // The wire as it is drawn, in the drawing laid over the stage.
            const own = board.element.getBoundingClientRect(), all = this.water.getBoundingClientRect(), { x, y, k } = board.view;
            await goes(way.getAttribute("d").replace(/(-?[\d.]+),(-?[\d.]+)/g, (_, a, b) => `${(own.left - all.left + x + a * k).toFixed(1)},${(own.top - all.top + y + b * k).toFixed(1)}`));
        };
        const stand = (node) => {
            if (over()) return;
            seen.nodes.add(node.id);
            board.follow(node);
            for (const pin of node.inputs) if (pin.wired && !pin.variable) seen.nodes.add(pin.wired.id);
            mark({ now: node.id, path: seen });
            const file = this.fileOf(node), text = files[file];
            if (node.role !== "start") { paper.light("now", [{ start: node.start, end: Math.min(node.end, endOfLine(text, node.start)) }], file); if (paper.file === file) paper.reveal(node.start); }
        };
        for (const one of moves) {
            if (over() || performance.now() > stop) break;
            if (one.kind === "go") {
                const turn = turns.get(one.node) ?? 0;
                turns.set(one.node, turn + 1);
                pace = Math.min(8, 1 + turn * 1.2);
                if (one.by.length === 0) { const pin = one.node.pins.run ? "run" : one.node.exits[0]?.id; if (pin) await hop(at(one.node, pin)); stand(one.node); await rest(.6); }
                for (const wire of one.by) {
                    const way = board.ways.get(wire.id);
                    if (over() || !way) break;
                    await hop(at(wire.from, wire.out));
                    seen.wires.add(wire.id);
                    mark({ now: wire.from.id, path: seen });
                    await along(way.path);
                    stand(wire.to);
                    if (!over()) this.conductor?.beat();
                }
                await rest(.5);
            } else if (one.kind === "call") {
                stand(one.node);
                const way = [...board.ways.values()].find((each) => each.call && each.from === one.node);
                if (way) { await hop(at(one.node, "run" in one.node.pins ? "run" : Object.keys(one.node.pins)[0])); await hop(this.startOf(way)); await along(way.path); }
                stand(one.to);
                const exit = one.to.exits[0]?.id;
                here = exit ? at(one.to, exit) : null;
            } else if (one.kind === "back") { mark({ now: one.node.id, path: seen }); const pin = one.node.pins.next ? "next" : "out"; if (one.node.pins[pin]) await hop(at(one.node, pin), 60); }
            else if (one.kind === "asks") { seen.nodes.add(one.node.id); mark({ now: one.node.id, path: seen }); await rest(1); }
            else if (one.kind === "worth") board.worth(one.node, one.pin, one.text);
            else if (one.kind === "print") { lines.push(one.line); paper.printed(lines, "comes"); if (one.node) mark({ now: one.node.id, path: seen }); await rest(1); }
        }
        fish.remove();
        if (!over()) this.settle();
    }
    startOf(way) { const [x, y] = /^M(-?[\d.]+),(-?[\d.]+)/.exec(way.path.getAttribute("d")).slice(1).map(Number), p = this.board.onScreen({ x, y }), box = this.water.getBoundingClientRect(); return { x: p.x - box.left, y: p.y - box.top }; }

    // ---- the hand, on the graph
    join(from, to) {
        const graph = this.graphWith(from.node), text = this.files[graph.file];
        if (from.run) {
            const [before, after] = from.side === "out" ? [from, to] : [to, from];
            return this.commit(move(graph.file, text, after.node, spotOf(graph, before.node, before.id)), { node: after.node, pin: "run", words: this.say.moved });
        }
        const [giver, taker] = from.side === "out" ? [from, to] : [to, from], pin = taker.node.inputs.find((one) => one.id === taker.id), out = giver.node.outputs.find((one) => one.id === giver.id);
        return this.commit(write(graph.file, taker.node, pin, out.variable || text.slice(giver.node.start, giver.node.end)), { node: taker.node, pin: pin.id, from: giver });
    }
    /** A wire let go in the empty, or a pin one pressed: what can come there. */
    loose(from, place, pressed = false) {
        const { say, board, project } = this, graph = this.graphWith(from.node), { file } = graph, text = this.files[file], groups = { wires: say.wires, file: say.file, library: say.library, flow: say.flow, variable: say.variable };
        if (!pressed) { board.pullTo(board.inWorld({ clientX: place.left, clientY: place.top })); board.element.classList.remove("pulls"); }
        const nameOf = (goal) => { const pin = [...goal.node.inputs, ...goal.node.outputs, ...goal.node.exits].find((one) => one.id === goal.id); return { title: pin?.name || goal.node.title, code: pin?.name ? goal.node.title : "" }; };
        const items = pressed ? board.goals(from).filter((goal) => goal.fits).map((goal) => ({ group: "wires", ...nameOf(goal), act: () => this.join(from, goal) })) : [];
        const adding = (spot, tools) => tools.map((tool) => ({ ...tool, act: () => this.put(file, spot, tool.text, from) }));
        if (from.side === "out") {
            const out = from.node.outputs.find((one) => one.id === from.id), spot = from.run ? spotOf(graph, from.node, from.id) : from.node.letter === "v" ? null : spotOf(graph, from.node, from.node.exits[0]?.id === "yes" ? "yes" : from.node.icon === "loop" ? "body" : "next");
            if (spot && (from.run || out.variable)) items.push(...adding(spot, toolbox(project, file, graph, spot, from.run ? null : { variable: out.name, type: out.type })));
        } else if (from.run) {
            const spot = spotBefore(from.node);
            if (spot) items.push(...adding(spot, toolbox(project, file, graph, spot)));
        } else {
            const pin = from.node.inputs.find((one) => one.id === from.id), owner = this.ownerOf(graph, from.node), choices = project.enums.get(pin.type)?.item.values.map((one) => `${pin.type}.${one.name}`) ?? [];
            const names = owner ? seenAt(graph, { before: owner.statement }).filter((one) => one.type === pin.type || !pin.type).map((one) => one.name) : [];
            for (const one of [...names, ...choices, ...(pin.type === "Bool" ? ["true", "false"] : [])]) if (!items.some((item) => item.title === one)) items.push({ group: "variable", title: one, mono: true, act: () => this.commit(write(file, from.node, pin, one), { node: from.node, pin: pin.id }) });
        }
        if (items.length === 0) { board.drop(); return null; }
        return menu({ root: this.panels, place, items: this.sorted(items, groups), groups, label: say.add, search: items.length > 6 ? say.search : "", empty: say.nothing, wide: true, onclose: () => board.drop() });
    }
    /** The items of a menu, group after group. */
    sorted(items, groups) { const order = Object.keys(groups); return items.map((item, i) => [item, i]).sort(([a, i], [b, j]) => order.indexOf(a.group) - order.indexOf(b.group) || i - j).map(([item]) => item); }
    /** The statement a value belongs to. */
    ownerOf(graph, node) { return node.letter === "s" ? node : graph.nodes.filter((one) => one.letter === "s" && one.start <= node.start && node.end <= one.end).at(-1) ?? null; }
    put(file, spot, code, from) {
        return this.commit(insert(file, this.files[file], spot, code), { node: from?.node ?? null, pin: from?.id ?? null, words: code.includes("\n") ? this.say.addedLines : this.say.added }).then((written) => { if (written) this.pickNew(file); });
    }
    pickNew(file) {
        const range = this.paper.lights.get("new")?.ranges[0], graph = [this.graphs.fun, this.graphs.main].find((one) => one?.file === file && one.nodes.some((node) => node.fresh && node.letter === "s")), node = graph?.nodes.find((one) => one.fresh && one.letter === "s" && (!range || one.start >= range.start));
        if (node) { this.pick(node, false); this.board.follow(node); }
    }
    /** Adds after the node that is picked, first in the function that is shown, or at the end of the program. */
    add(place) {
        const picked = this.board.picked && this.board.node(this.board.picked), graph = picked ? this.graphWith(picked) : this.graphs.fun ?? this.graphs.main, last = graph.begin ? null : graph.flow.at(-1)?.node, node = (picked && this.ownerOf(graph, picked)) ?? (picked?.role === "start" ? picked : graph.begin ?? last);
        const exit = !node || (node === last && node !== picked) ? "after" : node.exits[0]?.id ?? "next", spot = !node ? { last: this.files[graph.file].length } : node.role === "return" ? spotBefore(node) : spotOf(graph, node, exit), from = node && { node, id: node.pins[exit] ? exit : node.exits.at(-1)?.id ?? "run" };
        const items = toolbox(this.project, graph.file, graph, spot).map((tool) => ({ ...tool, act: () => this.put(graph.file, spot, tool.text, from) })), { say } = this, groups = { file: say.file, library: say.library, flow: say.flow, variable: say.variable };
        menu({ root: this.panels, place, items: this.sorted(items, groups), label: say.add, search: say.search, empty: say.nothing, wide: true, groups });
    }
    remove(node) {
        const graph = this.graphWith(node), edit = remove(graph.file, this.files[graph.file], node);
        return this.commit(edit, { node, pin: node.pins.run ? "run" : null, words: this.say.removed });
    }
    rename(node, name) { return this.commit(rename(this.fileOf(node), this.files[this.fileOf(node)], node.rename.name, name), { node, pin: node.exits[0].id }); }
    pick(node, scroll = true) {
        this.board.mark({ picked: node?.id ?? null });
        if (!node) { this.paper.light("node", []); return; }
        const file = this.fileOf(node);
        if (this.paper.file !== file) this.paper.open(file);
        this.paper.light("node", [{ start: node.start, end: node.end }], file);
        if (scroll) this.paper.reveal(node.start);
    }
    hover(node) {
        if (this.playing) return;
        const one = node ?? (this.board.picked && this.board.node(this.board.picked));
        if (!one) { this.paper.light("node", []); return; }
        this.paper.light("node", one.role === "start" ? [{ start: one.start, end: endOfLine(this.files[this.fileOf(one)], one.start) }] : [{ start: one.start, end: one.end }], this.fileOf(one));
    }
    /** Closes the function that is open: the program is alone again. */
    shut() {
        this.touch();
        this.uncard();
        this.shown = null;
        this.board.picked = null;
        this.board.free = false;
        this.render();
        this.paper.open(this.example.entry);
        this.paper.light("node", []);
        this.board.items.get(this.board.roved)?.focus({ preventScroll: true });
    }
    /** Shows another function, and its file. The tadpole goes in by the call one clicked. */
    async see(file, name, call = null) {
        const from = call && this.board.items.has(call.id) ? this.board.pinOnScreen(call, Object.keys(call.pins)[0]) : null;
        this.shown = { file, name };
        this.board.picked = null;
        this.board.free = false;
        this.render();
        this.paper.open(file);
        const { begin } = this.graphs.fun, way = begin.exits[0].id;
        this.paper.light("node", [{ start: begin.start, end: endOfLine(this.files[file], begin.start) }], file);
        this.paper.reveal(begin.start);
        this.tell("");
        if (from) { await wait(60); this.carry(from, this.board.pinOnScreen(begin, way)); }
    }

    // ---- the hand, on the code
    type(file, text) {
        const now = performance.now(), before = this.files, old = before[file];
        this.uncard();
        this.paper.light("new", []);
        this.paper.light("node", []);
        if (now - (this.lastTyped || -9999) > 900) this.keep(); else this.future = [];
        this.lastTyped = now;
        this.files = { ...before, [file]: text };
        this.doubt = null;
        this.board.picked = null;
        this.board.clearWorths();
        const [op] = between(this.drawn[file] ?? old, text), read = this.render();
        this.buttons();
        clearTimeout(this.later);
        this.later = setTimeout(() => {
            this.evaluate();
            if (!read || !op) return;
            // The other way round: from the line to its box.
            const at = op.start + op.text.length, graph = [this.graphs.fun, this.graphs.main].find((one) => one?.file === file && nodeAt(one, at)), node = graph && nodeAt(graph, at);
            if (!node || !this.board.items.has(node.id)) return;
            this.tell("");
            const place = this.paper.place(op.start), pin = node.inputs.find((one) => one.start <= at && at <= one.end)?.id ?? Object.keys(node.pins)[0], box = this.board.items.get(node.id);
            this.carry({ x: place.left, y: (place.top + place.bottom) / 2 }, this.board.pinOnScreen(node, pin)).then(() => { box.classList.remove("lands"); void box.offsetWidth; box.classList.add("lands"); });
        }, 380);
    }
    caret(file, at) {
        const name = functionAt(this.project, file, at);
        if (this.files[file] !== this.drawn[file]) return;
        if (name && (this.shown?.name !== name || this.shown.file !== file)) { this.shown = { file, name }; this.board.free = false; this.render(); }
        const graph = [this.graphs.fun, this.graphs.main].find((one) => one?.file === file && nodeAt(one, at)), node = graph && nodeAt(graph, at);
        this.board.mark({ picked: node && node.role !== "start" ? node.id : null });
        this.paper.light("node", node && node.role !== "start" ? [{ start: node.start, end: node.end }] : [], file);
        if (node) this.board.reveal(node);
    }
    tab(file) {
        this.paper.open(file);
        const first = this.project.files[file].items.find((item) => item.kind === "fun");
        if (file === this.example.entry ? this.shown && this.shown.file !== file : first && this.shown?.file !== file) { this.shown = file === this.example.entry ? null : { file, name: first.own.name }; this.board.free = false; this.render(); }
    }

    // ---- show me
    /** What the sentence above the stage talks about, on the drawing: a box, the pin to fill, and where its wire comes from. */
    aim() {
        const { graphs: { main }, example: { id } } = this, called = (name) => main.nodes.find((node) => node.calls?.name === name), given = (name) => { const node = main.nodes.find((one) => one.outputs.some((pin) => pin.variable === name)); return { node, id: node.outputs[0].id, side: "out", run: false }; };
        if (id === "files") return { node: called("canReach") };
        if (id === "calls" || id === "mistake") { const node = called(id === "calls" ? "caught" : "feed"); return { node, pin: node.inputs[1], from: given(id === "calls" ? "jumps" : "name") }; }
        const node = id === "loop" ? main.nodes.find((one) => one.sign) : main.nodes[0];
        return { node, pin: node.inputs.at(-1) };
    }
    /** The part of the drawing with this name: "field", "title", or a pin. */
    partOf(node, name) { return this.board.element.querySelector(`[data-key="${CSS.escape(`${node.id}/${name}`)}"]`); }
    /** Until somebody does something, that place has a ring. */
    hint() {
        const { node, pin, from } = this.aim();
        for (const part of from ? [this.partOf(from.node, from.id), this.partOf(node, pin.id)] : [this.partOf(node, pin ? `${pin.id}/field` : "title")]) part?.classList.add("hint");
    }
    unhint() { for (const part of this.board.element.querySelectorAll(".hint")) part.classList.remove("hint"); }
    /** Does, slowly, what the sentence above the stage asks for: the tadpole is the hand. */
    async demo() {
        this.touch();
        if (this.history.length > 0 || this.shown) { this.open(this.example.id); this.unhint(); }
        const { board, example, water: over } = this, control = new AbortController(), { signal } = control;
        const stop = () => control.abort(), clean = () => { this.element.removeEventListener("pointerdown", stop, true); guide.remove(); this.showMe.disabled = false; };
        const box = () => over.getBoundingClientRect(), local = (p) => ({ x: p.x - box().left, y: p.y - box().top }), middle = (element) => { const own = element.getBoundingClientRect(); return { x: own.left + own.width / 2, y: own.top + own.height / 2 }; };
        this.showMe.disabled = true;
        this.element.addEventListener("pointerdown", stop, true);
        const guide = tadpole(over, .95);
        let here = local(middle(this.showMe));
        here.y = Math.max(4, here.y);
        guide.put(here.x, here.y, 0);
        const go = async (to, onmove) => { const goal = local(to), dx = goal.x - here.x; await swim(over, `M${here.x},${here.y}C${here.x + dx * .3},${here.y + 30} ${goal.x - Math.max(40, Math.abs(dx) * .3)},${goal.y} ${goal.x},${goal.y}`, { fish: guide, speed: 430, signal, onmove }); here = goal; };
        const pull = async (from, to) => {
            await go(board.pinOnScreen(from.node, from.id));
            if (signal.aborted) return;
            await wait(180);
            board.pullFrom(from);
            await go(board.pinOnScreen(to.node, to.id), (x, y) => { const own = box(); board.pullTo(board.inWorld({ clientX: x + own.left, clientY: y + own.top })); });
            await wait(260);
            board.drop();
            if (!signal.aborted) await this.join(from, to);
        };
        const { node, pin, from } = this.aim(), writes = (text) => this.commit(write(this.fileOf(node), node, pin, text), { node, pin: pin.id });
        try {
            if (from) await pull(from, { node, id: pin.id });
            else if (example.id === "files") {
                await go(middle(this.partOf(node, "title")));
                await wait(240);
                if (!signal.aborted) this.see(node.calls.file, node.calls.name, node);
            } else {
                const field = this.partOf(node, `${pin.id}/field`);
                await go(middle(field));
                if (signal.aborted) return;
                if (example.id === "choice") {
                    const list = board.values(node, pin, node.title, field);
                    await wait(520);
                    list.pick("Mood.Playful");
                    await wait(620);
                    if (!signal.aborted) { list.close(); await writes("Mood.Playful"); }
                    return;
                }
                field.textContent = "5";
                await wait(420);
                await writes("5");
                guide.remove();
                await wait(900);
                if (!signal.aborted) await this.play();
            }
        } finally { clean(); }
    }
}
