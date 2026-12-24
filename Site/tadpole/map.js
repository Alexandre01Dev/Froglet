// A project seen from above. Its files are the leaves of a pond, its functions stand on them, and a wire goes from each
// function to the ones it calls. All of it is read from the code of the files (examples.js, inn).
import { calm, h } from "./dom.js";
import { inn } from "./examples.js";
import { callsOf, readProject } from "./graph.js";
import { commentAbove, said } from "./parse.js";
import { swim } from "./swimmer.js";

const { cos, sin, PI, hypot, abs } = Math;
// The leaves, in a picture that is `w` wide and `h` high: x, y, half its width, where its notch is, the side of its name (1
// under it, -1 over it); then its functions.
const WIDE = {
    w: 700, h: 500,
    "main.flet": [92, 238, 84, 2.5, 1, [0, 0]], "desk.flet": [290, 108, 100, 4.9, 1, [-24, -27], [14, 27]], "kitchen.flet": [292, 382, 100, 2.3, 1, [-30, -27], [26, 27]],
    "rooms.flet": [506, 140, 100, 5.5, -1, [34, -27], [-34, 27]], "sky.flet": [590, 382, 96, .5, 1, [-10, -27], [18, 28]],
};
const TALL = {
    w: 360, h: 600, aside: { "kitchen.flet": -40 }, // a name of a file that makes room for a wire
    "main.flet": [84, 78, 70, 2.5, -1, [0, 0]], "desk.flet": [262, 128, 90, 5.6, -1, [-20, -25], [30, 25]], "kitchen.flet": [94, 266, 88, 2.4, 1, [-20, -25], [20, 25]],
    "rooms.flet": [264, 350, 90, .1, 1, [-34, -25], [32, 25]], "sky.flet": [128, 498, 88, 2.2, 1, [-16, -25], [12, 25]],
};

/** A leaf with its notch, its veins, and the water it moves. */
function leaf([x, y, wide, turn]) {
    const high = wide * .78, at = (angle, far = 1) => `${(x + cos(angle) * wide * far).toFixed(1)},${(y + sin(angle) * high * far).toFixed(1)}`, open = .2;
    const water = [1.13, 1.25].map((far, i) => h("path", { class: "pond-water", d: `M${at(turn + 2.2 + i * .5, far)}A${wide * far},${high * far} 0 0 1 ${at(turn + 3.7 + i * .35, far)}` }));
    const veins = [.62, 1.36, 2.1, 2.84, 3.6, 4.36, 5.1, 5.7].map((angle) => `M${at(turn + angle, .2)}Q${at(turn + angle + .06, .55)} ${at(turn + angle + .02, .84)}`).join("");
    return h("g", {}, ...water, h("path", { class: "pond-leaf", d: `M${at(turn, .12)}Q${at(turn + open * 1.5, .55)} ${at(turn + open)}A${wide},${high} 0 1 1 ${at(turn - open)}Q${at(turn - open * .5, .55)} ${at(turn, .12)}Z` }), h("path", { class: "pond-veins", d: veins }));
}

export class Pond {
    constructor(element, about, say) {
        const project = readProject(inn(say)), title = (one) => said(commentAbove(project.texts[one.file], one.item.start))[0] ?? one.name;
        Object.assign(this, { element, about, say, project, calls: callsOf(project), titles: new Map([...project.functions.values()].map((one) => [one.name, title(one)])) });
        this.svg = h("svg", { class: "pond", "aria-hidden": "true" });
        this.places = new Map([...project.functions.values()].map((one) => [one.name, h("button", { type: "button", class: "pond-name", "data-name": one.name, onclick: () => this.pick(one.name, true) }, one.name)]));
        element.setAttribute("role", "group");
        element.setAttribute("aria-label", say.map);
        element.replaceChildren(this.svg, ...this.places.values());
        this.draw();
        this.pick("price");
        let width = element.clientWidth;
        new ResizeObserver(() => { if (abs(element.clientWidth - width) < 2) return; width = element.clientWidth; this.draw(); this.pick(this.name); }).observe(element);
    }
    draw() {
        const picture = this.element.clientWidth < 520 ? TALL : WIDE, { element, svg, project } = this, k = element.clientWidth / picture.w, boxes = new Map();
        element.style.height = `${picture.h * k}px`;
        svg.setAttribute("viewBox", `0 0 ${picture.w} ${picture.h}`);
        const files = Object.keys(project.files);
        svg.replaceChildren(...files.map((file) => leaf(picture[file])), ...files.map((file) => { const [x, y, wide, , side] = picture[file]; const label = document.createElementNS("http://www.w3.org/2000/svg", "text"); label.setAttribute("x", x + (picture.aside?.[file] ?? 0)); label.setAttribute("y", side > 0 ? y + wide * .78 + 21 : y - wide * .78 - 12); label.setAttribute("class", "pond-file"); label.textContent = file; return label; }));
        for (const file of files) [...project.functions.values()].filter((one) => one.file === file).forEach((one, i) => {
            const [dx, dy] = picture[file][5 + i], x = picture[file][0] + dx, y = picture[file][1] + dy, button = this.places.get(one.name);
            button.style.left = `${x * k}px`;
            button.style.top = `${y * k}px`;
            boxes.set(one.name, { x, y, w: button.offsetWidth / k / 2 + 5, h: button.offsetHeight / k / 2 + 4 });
        });
        // A wire leaves the edge of a name for the edge of the other, and bends a little: to the side where no other name is.
        const edge = (box, to) => { const dx = to.x - box.x, dy = to.y - box.y, part = Math.min(box.w / (abs(dx) || .01), box.h / (abs(dy) || .01)); return { x: box.x + dx * part, y: box.y + dy * part }; };
        const labels = files.map((file) => { const [x, y, wide, , side] = picture[file]; return { x: x + (picture.aside?.[file] ?? 0), y: side > 0 ? y + wide * .78 + 17 : y - wide * .78 - 16, w: file.length * 4 + 6, h: 9 }; });
        this.wires = this.calls.filter((call) => call.from.name).map((call, i) => {
            const from = boxes.get(call.from.name), to = boxes.get(call.to.name), long = hypot(to.x - from.x, to.y - from.y), others = [...boxes.values(), ...labels].filter((box) => box !== from && box !== to);
            const bent = (bend) => ({ x: (from.x + to.x) / 2 - (to.y - from.y) / long * bend, y: (from.y + to.y) / 2 + (to.x - from.x) / long * bend });
            const met = ({ x, y }) => Array.from({ length: 23 }, (_, n) => (n + 1) / 24).filter((t) => { const u = 1 - t, px = u * u * from.x + 2 * u * t * x + t * t * to.x, py = u * u * from.y + 2 * u * t * y + t * t * to.y; return others.some((box) => abs(px - box.x) < box.w + 3 && abs(py - box.y) < box.h + 3); }).length;
            const own = (i % 2 ? 1 : -1) * Math.min(26, long * .13), middle = [own, -own, 0, own * 2, -own * 2, own * 3, -own * 3].map(bent).reduce((best, one) => (met(one) < met(best) ? one : best));
            const a = edge(from, middle), b = edge(to, middle), d = `M${a.x.toFixed(1)},${a.y.toFixed(1)}Q${middle.x.toFixed(1)},${middle.y.toFixed(1)} ${b.x.toFixed(1)},${b.y.toFixed(1)}`, path = h("path", { class: "pond-wire", d });
            const angle = Math.atan2(b.y - middle.y, b.x - middle.x), wing = (turn) => `${(b.x - cos(angle + turn) * 8).toFixed(1)},${(b.y - sin(angle + turn) * 8).toFixed(1)}`, point = h("path", { class: "pond-wire", d: `M${wing(.5)}L${b.x.toFixed(1)},${b.y.toFixed(1)}L${wing(-.5)}` });
            svg.append(path, point);
            return { from: call.from.name, to: call.to.name, d, parts: [path, point] };
        });
    }
    /** Shows who calls a function, and whom it calls. */
    async pick(name, swims = false) {
        const { say, svg } = this, one = this.project.functions.get(name), before = this.wires.filter((wire) => wire.to === name), after = this.wires.filter((wire) => wire.from === name);
        this.name = name;
        this.stops?.abort();
        const { signal } = this.stops = new AbortController(), light = (wires, kind) => wires.forEach((wire) => { wire.parts.forEach((part) => part.classList.add(kind)); this.places.get(kind === "comes-in" ? wire.from : wire.to).classList.add(kind); });
        for (const [other, button] of this.places) { button.classList.remove("comes-in", "goes-out"); button.setAttribute("aria-pressed", String(other === name)); }
        for (const wire of this.wires) wire.parts.forEach((part) => part.classList.remove("comes-in", "goes-out"));
        const names = (list, none) => (list.length === 0 ? none : list.flatMap((to, i) => [i > 0 ? ", " : "", h("button", { type: "button", onclick: () => { this.pick(to, true); this.places.get(to).focus({ preventScroll: true }); } }, to)]));
        this.about.replaceChildren(
            h("p", { class: "about-name" }, h("b", {}, this.titles.get(name)), " ", h("code", {}, one.file)),
            h("p", { class: "about-in" }, `${say.calledBy} `, names(before.map((wire) => wire.from), say.theProgram)),
            after.length > 0 ? h("p", { class: "about-out" }, `${say.callsThese} `, names(after.map((wire) => wire.to))) : h("p", {}, say.callsNothing));
        if (!swims || calm.matches) { light(before, "comes-in"); light(after, "goes-out"); return; }
        const go = (wires, kind) => Promise.all(wires.map((wire) => swim(svg, wire.d, { speed: 330, size: .74, signal }))).then((all) => all.every(Boolean));
        light(before, "comes-in");
        if (!(await go(before))) return;
        light(after, "goes-out");
        await go(after);
    }
}
