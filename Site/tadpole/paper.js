// The code beside the graph: its files, its lines and their colours, the field one types in, and what lights up in it. A
// place that changed is shown for a moment, so that one sees how small the change is.
import { h, icon } from "./dom.js";
import { colours } from "./parse.js";

/** A text with its colours, as elements of a `pre`. */
export function painted(text) {
    const out = [];
    let at = 0;
    for (const word of colours(text)) {
        if (word.start > at) out.push(text.slice(at, word.start));
        out.push(h("span", { class: `c-${word.colour}` }, text.slice(word.start, word.end)));
        at = word.end;
    }
    out.push(text.slice(at));
    return out;
}

export class Paper {
    /** `on` hears type(file, text), caret(file, at), tab(file) and run(). `ask(what, file, at)` asks the compiler what can be written. */
    constructor(element, { say, on, ask, choices }) {
        Object.assign(this, { element, say, on, file: "", texts: {}, lights: new Map() });
        this.tabs = h("div", { class: "tabs", role: "tablist" });
        this.runs = h("button", { type: "button", class: "play", onclick: () => on.run() }, icon("start", true), h("span", {}, say.run));
        this.numbers = h("div", { class: "numbers", "aria-hidden": "true" });
        this.code = h("code");
        this.bars = h("div", { class: "bars", "aria-hidden": "true" });
        this.field = h("textarea", { spellcheck: "false", autocapitalize: "off", autocomplete: "off", "aria-label": say.code, wrap: "off" });
        this.text = h("div", { class: "text" }, this.bars, h("pre", { "aria-hidden": "true" }, this.code), this.field);
        this.sheet = h("div", { class: "sheet" }, this.numbers, this.text);
        this.wrong = h("div", { class: "mistakes", "aria-live": "polite" });
        this.lines = h("pre", { class: "printed", tabindex: "0", "aria-label": say.prints });
        element.replaceChildren(h("div", { class: "paper-head" }, this.tabs, this.runs), this.sheet, this.wrong, h("div", { class: "prints" }, h("p", {}, say.prints), this.lines));

        const { field } = this;
        field.addEventListener("input", () => { this.texts[this.file] = field.value; this.paint(); on.type(this.file, field.value); });
        const caret = () => { if (document.activeElement === field) on.caret(this.file, field.selectionStart); };
        for (const type of ["keyup", "click"]) field.addEventListener(type, caret);
        field.addEventListener("keydown", (event) => {
            if (event.key === "Enter" && !event.isComposing && !event.metaKey && !event.ctrlKey) {
                // The next line begins under this one, or a step further after a brace.
                const { value, selectionStart: at } = field, line = value.slice(value.lastIndexOf("\n", at - 1) + 1, at);
                event.preventDefault();
                document.execCommand("insertText", false, `\n${/^\s*/.exec(line)[0]}${/\{\s*$/.test(line) ? "    " : ""}`);
            }
        });
        // The names one can write, from the compiler, as in the other blocks of code of the site.
        if (choices) field.addEventListener("focus", () => choices().then(({ suggestions }) => suggestions(field, { words: { choices: say.suggestions }, ask: (what, at) => ask(what, this.file, at), place: (at) => this.place(at) })).catch(() => {}), { once: true });
    }
    /** The files of a program, and the one that is open. */
    show(files, file) {
        this.texts = { ...files };
        const names = Object.keys(files);
        if (names.join() !== [...this.tabs.children].map((tab) => tab.dataset.file).join()) {
            this.tabs.replaceChildren(...names.map((name) => h(names.length > 1 ? "button" : "span", { class: "tab", type: names.length > 1 ? "button" : null, role: names.length > 1 ? "tab" : null, "data-file": name, onclick: names.length > 1 ? () => this.on.tab(name) : null }, name)));
        }
        this.open(file);
    }
    open(file) {
        const other = this.file !== file;
        this.file = file;
        for (const tab of this.tabs.children) if (tab.getAttribute("role")) tab.setAttribute("aria-selected", String(tab.dataset.file === file));
        if (this.field.value !== this.texts[file]) {
            const { selectionStart: at } = this.field, held = document.activeElement === this.field;
            this.field.value = this.texts[file];
            if (held && !other) this.field.setSelectionRange(at, at);
        }
        this.paint();
        if (other) { this.sheet.scrollTop = 0; this.sheet.scrollLeft = 0; }
    }
    paint() {
        const text = this.texts[this.file];
        this.code.replaceChildren(...painted(text), text.endsWith("\n") || text === "" ? " " : "");
        this.numbers.textContent = text.split("\n").slice(0, text.endsWith("\n") ? -1 : undefined).map((_, i) => i + 1).join("\n");
        this.draw();
    }
    /** Lights places of the open file: `name` is why (node, now, new, wrong), ranges are { start, end }. */
    light(name, ranges = [], file = this.file) {
        this.lights.set(name, { file, ranges });
        this.draw();
    }
    draw() {
        const text = this.texts[this.file] ?? "", out = [];
        for (const [name, { file, ranges }] of this.lights) {
            if (file !== this.file) continue;
            for (const range of ranges) {
                const first = this.lineOf(range.start), last = this.lineOf(range.end);
                for (let line = first.line; line <= last.line; line++) {
                    const whole = text.split("\n")[line] ?? "", margin = /^\s*/.exec(whole)[0].length;
                    const from = name === "node" || name === "now" ? 0 : line === first.line ? first.column : margin, to = line === last.line ? last.column : whole.length;
                    const bar = h("i", { class: `bar of-${name}`, style: { top: `calc(${line} * var(--line))`, left: from ? `${from}ch` : "0", width: name === "node" || name === "now" ? "100%" : `${Math.max(1, to - from)}ch` } });
                    out.push(bar);
                }
            }
        }
        this.bars.replaceChildren(...out);
    }
    lineOf(at) { const before = (this.texts[this.file] ?? "").slice(0, at).split("\n"); return { line: before.length - 1, column: before.at(-1).length }; }
    /** The place of a letter in the window. */
    place(at) {
        const { line, column } = this.lineOf(at), box = this.code.getBoundingClientRect(), style = getComputedStyle(this.code), high = parseFloat(style.lineHeight);
        this.letter ??= (() => { const probe = h("span", { style: { position: "absolute", visibility: "hidden" } }, "0".repeat(40)); this.code.append(probe); const { width } = probe.getBoundingClientRect(); probe.remove(); return width / 40; })();
        const left = box.left + column * this.letter, top = box.top + line * high;
        return { left, right: left + this.letter, top, bottom: top + high };
    }
    /** A line goes in view, inside its own panel: the page does not move. */
    reveal(at) {
        const { line, column } = this.lineOf(at), high = parseFloat(getComputedStyle(this.code).lineHeight), top = line * high, { sheet } = this;
        if (top < sheet.scrollTop + 4 || top + high > sheet.scrollTop + sheet.clientHeight - 24) sheet.scrollTo({ top: Math.max(0, top - sheet.clientHeight * .4), behavior: "auto" });
        const x = column * (this.letter ?? 7.8);
        if (x < sheet.scrollLeft || x > sheet.scrollLeft + sheet.clientWidth - 90) sheet.scrollLeft = Math.max(0, x - sheet.clientWidth * .5);
    }
    /** What the compiler refuses in this text, under the code, and the words it is about. */
    mistakes(problems, link) {
        const at = ({ line, column }) => this.texts[this.file].split("\n").slice(0, line - 1).reduce((sum, one) => sum + one.length + 1, 0) + column - 1;
        this.light("wrong", problems.filter((one) => one.file === this.file).map((one) => ({ start: at(one), end: at(one) + Math.max(1, one.length ?? 1) })));
        this.wrong.replaceChildren(...problems.slice(0, 2).map((one) => h("p", {}, h("b", {}, `${this.say.line.replace("[line]", one.line)} `), one.message, " ", one.code ? link(one.code) : null)));
    }
    printed(lines, state = "") {
        this.lines.replaceChildren(...lines.flatMap((line, i) => [i > 0 ? "\n" : "", h("span", { class: i === lines.length - 1 && state === "comes" ? "comes" : "" }, line || " ")]));
        this.lines.classList.toggle("says", state === "says");
        // The place grows with what is printed, up to four lines, and does not go back under the reader's eyes.
        this.rows = Math.max(this.rows ?? 2, Math.min(4, lines.length));
        this.lines.style.setProperty("--rows", this.rows);
        this.lines.scrollTop = this.lines.scrollHeight;
    }
    running(yes) {
        this.runs.replaceChildren(icon(yes ? "stop" : "start", true), h("span", {}, yes ? this.say.stop : this.say.run));
        this.runs.classList.toggle("on", yes);
    }
}
