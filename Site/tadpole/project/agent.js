// An agent at work in the inn. Somebody asks it for a small change; it asks pond two questions, opens one file, and runs one
// test. On the water one sees what each step taught it, and at the foot how much it has read.
import { calm, h } from "../dom.js";
import { colours } from "../parse.js";
import { jsonText } from "./answers.js";
import { lengths, sizeOf } from "./lengths.js";

const FILE = "rooms/prices.flet", TEST = "prices_test.flet", NAME = `${FILE}#discount`;
/** The change it makes: the price, and the line above it that says what the price is. .work/pond/check.mjs makes the same one
 *  and gives it to frog: the test passes. */
export const change = (text, say) => text.replace(say.title.discount, say.half).replace("return flies - flies / 3", "return flies / 2");
/** What frog prints for its test, without the times. */
export const passes = [`ok    ${TEST} › testNights`, "1 test passed"];

function coloured(text) {
    const out = [];
    let at = 0;
    for (const { start, end, colour } of colours(text)) { out.push(text.slice(at, start), h("span", { class: `c-${colour}` }, text.slice(start, end))); at = end; }
    return [...out, text.slice(at)];
}

export class Agent {
    /** `oncompiler` opens the real project, at the end of the words. */
    constructor({ pond, files, water, say, oncompiler }) {
        Object.assign(this, { water, at: -1, timers: [] });
        const find = pond.find(say.asks), impact = pond.impact(NAME), asks = { what: say.asks }, about = { symbol: "discount" };
        const lines = files[FILE].split("\n"), changed = change(files[FILE], say).split("\n"), from = lines.findIndex((line) => line.includes(say.title.discount)), row = (kind, line) => h("div", { class: `errand-${kind}` }, coloured(line || " "));
        const code = lines.slice(from).filter((line, i, all) => line || i < all.length - 1).flatMap((line, i) => (line === changed[from + i] ? [row("same", line)] : [row("old", line), row("new", changed[from + i])]));
        const call = (tool, args) => [h("b", {}, tool), ` ${JSON.stringify(args)}`], received = (command, body) => jsonText(pond.json(command, body));
        this.steps = [
            { says: say.stepFind, call: call("pond_find", asks), got: received("find", find), shows: () => water.light(new Map(find.results.map(({ symbol }, i) => [symbol.id, i === 0 ? 1 : 3]))) },
            { says: say.stepImpact, call: call("pond_impact", about), got: received("impact", impact), shows: (moves) => water.show({ command: "impact", id: NAME, results: impact.all, falls: moves, moves }), lasts: 1200 },
            { says: say.stepOpen, call: [FILE], got: [h("div", { class: "errand-code" }, code)], shows: () => water.light(new Map([[NAME, 1], [`${FILE}#price`, 0]]), { open: FILE }) },
            { says: say.stepTest, call: [h("b", {}, "frog test"), ` ${TEST}`], got: passes.map((line) => h("div", {}, line)), shows: () => water.light(new Map([[`${TEST}#testNights`, 1], [`${FILE}#price`, 3], [NAME, 3]]), { blooms: true }) },
        ];
        this.buttons = this.steps.map(({ says, call: words }, i) => h("button", { type: "button", class: "errand-step", onclick: () => this.go(i, true) }, h("span", {}, says), h("code", {}, words)));
        this.got = h("div", { class: "seen-text errand-got", tabindex: "0", role: "region", "aria-label": say.received });
        const size = (command, body) => sizeOf(JSON.stringify(pond.json(command, body))), read = [{ bytes: size("find", find), name: "0" }, { bytes: size("impact", impact), name: "1" }, { bytes: sizeOf(files[FILE]), name: "2" }];
        this.lengths = lengths([{ says: say.hasRead, parts: read }, { says: say.wholeInn, parts: Object.entries(files).map(([file, text]) => ({ bytes: sizeOf(text), name: file === FILE ? "2" : "" })) }], say.bytes);
        const [before, link, after] = say.small.split(/\[|\]/);
        this.parts = [
            h("div", { class: "errand" },
                h("p", { class: "errand-asked" }, say.errand),
                h("ol", { class: "errand-steps" }, ...this.buttons.map((button) => h("li", {}, button))),
                this.got,
                h("div", { class: "errand-read" }, this.lengths, h("p", {}, before, h("button", { type: "button", onclick: oncompiler }, link), after))),
        ];
    }
    /** Shows a step: on the water, and what the agent received. Pressed by somebody, the others wait for them. */
    go(i, pressed = false) {
        if (pressed) this.stop();
        this.at = i;
        this.buttons.forEach((button, n) => { button.setAttribute("aria-pressed", String(n === i)); button.classList.toggle("done", n < i); });
        this.got.replaceChildren(...this.steps[i].got.map((one) => one.cloneNode(true)));
        this.got.scrollTop = 0;
        for (const part of this.lengths.querySelectorAll("[data-part]")) part.toggleAttribute("data-on", part.dataset.part === String(i));
        const shown = this.steps[i].shows(!calm.matches);
        return (shown?.last ?? 700) + (this.steps[i].lasts ?? 1700);
    }
    /** The first time, the four steps come one after the other. */
    comes() {
        if (this.at >= 0 || calm.matches) { this.go(max(0, this.at)); return; }
        const next = (i) => { const lasts = this.go(i); if (i < this.steps.length - 1) this.timer = setTimeout(() => next(i + 1), lasts); };
        next(0);
    }
    stop() { clearTimeout(this.timer); }
}
const { max } = Math;
