// The three ways to look at a project hang on a wire, like the programs of the stage: a tadpole rests on the one that is
// open, and swims to the next.
import { calm, h } from "../dom.js";
import { swim, tadpole } from "../swimmer.js";

export class Wire {
    /** `names` are { inn: "L'auberge", … }; `onopen(name)` hears which one is asked for. */
    constructor(names, { label, onopen }) {
        this.fish = h("svg", { class: "choose-fish", "aria-hidden": "true" });
        this.choices = new Map(Object.entries(names).map(([name, says]) => [name, h("button", { type: "button", class: "choice-name", "aria-pressed": "false", onclick: () => onopen(name) }, h("i", { class: "choice-pin" }), h("span", {}, says))]));
        this.element = h("div", { class: "choose", role: "group", "aria-label": label }, h("div", { class: "choose-line" }), ...this.choices.values(), this.fish);
        // Names wrap when the window is narrow, and move when their letters come.
        new ResizeObserver(() => this.rest()).observe(this.element);
    }
    pin(name) {
        const box = this.choices.get(name).firstElementChild.getBoundingClientRect(), own = this.element.getBoundingClientRect();
        return { x: box.left - own.left + box.width / 2, y: box.top - own.top + box.height / 2 };
    }
    rest() {
        if (!this.open || !this.element.clientWidth) return;
        const { x, y } = this.pin(this.open);
        (this.rests ??= tadpole(this.fish, .66)).put(x + 1, y, 0, 0, .8);
    }
    choose(name) {
        const { open: before } = this;
        this.open = name;
        for (const [one, button] of this.choices) button.setAttribute("aria-pressed", String(one === name));
        this.swims?.abort();
        this.swims = new AbortController();
        if (!before || calm.matches || !this.rests) return this.rest();
        const from = this.pin(before), to = this.pin(name), dip = Math.abs(to.y - from.y) < 4 ? 0 : 14;
        swim(this.fish, `M${from.x},${from.y}C${(from.x * 2 + to.x) / 3},${from.y + dip} ${(from.x + to.x * 2) / 3},${to.y - dip} ${to.x},${to.y}`, { fish: this.rests, speed: 520, signal: this.swims.signal }).then((whole) => whole && this.rest());
    }
}
