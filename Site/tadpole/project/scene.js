// The inn, seen from above: a leaf for a file, the names of its functions on it, a thin line for each call. A stone falls on a
// function, rings go out on the water, and what a change can reach lights up when they come, the nearest first.
import { h } from "../dom.js";
import { swim } from "../swimmer.js";
import { MIDDLE, TALL, WIDE } from "./places.js";
import { Pool } from "./pool.js";
import { FLAT, leaf, line, pill } from "./shapes.js";

const { max, min } = Math;
const nameOf = (id) => id.slice(id.indexOf("#") + 1 || id.length), folderOf = (file) => (file.includes("/") ? file.split("/")[0] : "own");

export class Water extends Pool {
    constructor(element, { pond, facts, say, titles, onpick }) {
        super(element);
        Object.assign(this, { pond, facts });
        this.leaves = h("svg", { class: "water-leaves", "aria-hidden": "true" });
        this.lines = h("svg", { class: "water-lines", "aria-hidden": "true" });
        this.drops = new Map(facts.flatMap((file) => file.declarations.filter((one) => one.kind === "function").map((one) => [one.id, h("button", { type: "button", class: "drop", "data-id": one.id, "data-folder": folderOf(file.path), title: titles[one.name] ?? null, "aria-pressed": "false", onclick: () => onpick(one.id) }, one.name)])));
        this.start = h("i", { class: "drop-start", "aria-hidden": "true" }, h("svg", { viewBox: "0 0 16 16" }, h("path", { d: "M4.4 2.9v10.2L13 8z" })));
        const files = facts.map((file) => h("div", { role: "group", "aria-label": file.path }, ...file.declarations.map((one) => this.drops.get(one.id) ?? null)));
        element.setAttribute("role", "group");
        element.setAttribute("aria-label", say.map);
        element.replaceChildren(this.rings, this.leaves, this.lines, ...files, this.start, this.above);
        this.begin();
    }
    // ---- what stands still
    draw() {
        const again = this.fit((wide) => (wide < 520 ? TALL : wide < 760 ? MIDDLE : WIDE)), { element, facts, drops, place } = this;
        if (again === null) return;
        this.paint(performance.now() - this.started);
        if (!again) return;
        for (const [name, value] of [["--letters", place.letters], ["--pad", place.pad], ["--tall", place.tall]]) element.style.setProperty(name, value / place.w * 100);
        element.style.setProperty("--files", `${place.small ?? 11.5}px`);
        element.style.setProperty("--folders", `${place.small ? 17 : 20}px`);
        for (const svg of [this.leaves, this.lines]) svg.setAttribute("viewBox", `0 0 ${place.w} ${place.h}`);
        const spots = this.spots = new Map(), text = (x, y, words, more) => { const one = document.createElementNS("http://www.w3.org/2000/svg", "text"); one.setAttribute("x", x); one.setAttribute("y", y); for (const [name, value] of Object.entries(more)) one.setAttribute(name, value); one.textContent = words; return one; };
        this.boxes = new Map();
        const put = (button, x, y) => { button.style.left = `${x / place.w * 100}%`; button.style.top = `${y / place.h * 100}%`; };
        const drawn = facts.map(({ path }) => {
            const [x, y, half, , side, aside, own] = place.leaves[path], { shape, veins } = leaf(place.leaves[path]), folder = folderOf(path);
            for (const [name, [dx, dy]] of Object.entries(own)) {
                const id = name ? `${path}#${name}` : path, box = { ...(name ? pill(name, [x + dx, y + dy], place) : { x: x + dx, y: y + dy, w: 9, h: 9 }), id, file: path };
                spots.set(id, box);
                put(name ? drops.get(id) : this.start, box.x, box.y);
            }
            const flower = path.endsWith("_test.flet") ? h("g", { class: "flower", transform: `translate(${x + half * .74} ${y - half * .52})` }, ...[-72, 72, -48, 48, -24, 24, 0].map((turn) => h("path", { d: "M0 3C-6-3-5.5-13 0-18 5.5-13 6-3 0 3Z", style: { "--turn": `${turn}deg` } })), h("circle", { cy: -.5, r: 3.6 })) : null;
            const all = h("g", { class: "leaf", "data-folder": folder }, h("path", { class: "leaf-shade", d: shape }), h("path", { class: "leaf-shape", d: shape }), h("path", { class: "leaf-veins", d: veins }), flower, text(x + aside, side > 0 ? y + half * FLAT + (place.small ? 14 : 17) : y - half * FLAT - 9, path.split("/").at(-1), { class: "leaf-file" }));
            all.style.transformOrigin = `${x}px ${y}px`;
            this.boxes.set(path, { x, y, half, element: all });
            return all;
        });
        this.leaves.replaceChildren(...Object.entries(place.names).map(([name, [x, y, turn]]) => text(x, y, name, { class: "folder", "data-folder": name, transform: `rotate(${turn} ${x} ${y})` })), ...drawn);
        // A line under, always there, and the same over it, which lights.
        this.ways = this.pond.links.filter((link) => link.edge === "call").map(({ src, dst }) => {
            const { d, end } = line(spots.get(src.id), spots.get(dst.id), place.bends[`${nameOf(src.id)}>${nameOf(dst.id)}`] ?? 0), made = (kind) => h("path", { class: kind, d, pathLength: kind === "way-lit" ? 1 : null }), head = (kind) => h("circle", { class: kind, cx: end.x.toFixed(1), cy: end.y.toFixed(1), r: kind === "way-end" ? 2.8 : 3.6 });
            return { from: src.id, to: dst.id, d, under: h("g", { class: "way" }, made("way-line"), head("way-end")), over: h("g", { class: "way-over" }, made("way-lit"), head("way-tip")) };
        });
        this.lines.replaceChildren(...this.ways.map((way) => way.under), ...this.ways.map((way) => way.over));
        if (this.shown) this.show({ ...this.shown, falls: false, moves: false });
    }

    // ---- an answer
    /**
     * Shows the answer of a question: which question, about which function, and pond's own results. While the stone falls, the
     * pond is as before any question; when it lands, what is not named goes quiet and the first ring leaves. Answers when each
     * function is reached, in milliseconds from now.
     */
    show({ command, id, results, falls = true, moves = true }) {
        const turn = ++this.turn, { element, drops, ways, spots, boxes } = this, stone = spots.get(id), still = this.still || !moves;
        this.shown = { command, id, results };
        this.stops?.abort();
        const { signal } = this.stops = new AbortController();
        this.stop();
        const reached = results.filter(({ symbol }) => spots.has(symbol.id)).map(({ symbol, depth = 1 }) => ({ ...spots.get(symbol.id), depth })), times = this.times(stone, reached, { still, falls }), { begin, far, at, steps, last } = times;
        const time = (thing, ms) => thing.style.setProperty("--at", `${max(0, ms - begin).toFixed(0)}ms`);
        for (const [one, button] of drops) button.setAttribute("aria-pressed", String(one === id));
        element.classList.remove("answers", "moves");
        for (const way of ways) way.over.classList.remove("on");
        void element.offsetWidth;
        const lit = new Set(reached.map((one) => spots.get(one.id).file).concat(stone.file));
        const lands = () => {
            this.landed = turn;
            element.dataset.asks = command;
            element.classList.toggle("moves", !still);
            element.classList.add("answers");
            for (const [one, thing] of [...drops, ["main.flet", this.start]]) {
                const step = steps.get(one);
                time(thing, at.get(one) ?? begin);
                thing.toggleAttribute("data-quiet", step === undefined);
                thing.toggleAttribute("data-stone", step === 0);
                if (step > 0) thing.dataset.step = min(step, 4); else delete thing.dataset.step;
            }
            for (const [file, { element: one }] of boxes) {
                time(one, max(begin, ...reached.filter((spot) => spot.file === file).map((spot) => at.get(spot.id))));
                one.toggleAttribute("data-quiet", !lit.has(file));
                one.toggleAttribute("data-blooms", command === "impact" && lit.has(file));
                one.removeAttribute("data-open");
            }
            for (const way of ways) {
                const [near, away] = command === "calls" ? [way.from, way.to] : [way.to, way.from], first = steps.get(near), next = steps.get(away), on = command === "impact" ? first !== undefined && next > 0 && next <= first + 1 : near === id && next !== undefined;
                way.under.toggleAttribute("data-quiet", !on);
                if (!on) continue;
                const leaves = at.get(near) + (first === 0 ? 40 : 20), comes = max(leaves + 220, at.get(away));
                way.over.dataset.step = min(next, 4);
                time(way.over, leaves);
                way.over.style.setProperty("--long", `${(comes - leaves).toFixed(0)}ms`);
                way.over.classList.add("on");
            }
        };
        if (begin === 0) lands(); else this.falling = setTimeout(lands, begin);
        this.started = performance.now();
        const impact = command === "impact", around = boxes.get(stone.file), rest = impact ? { x: around.x, y: around.y, half: around.half } : null;
        if (still) { this.rest = rest && { ...rest, from: -900 }; this.paint(0); return { at, last }; }
        this.rippling({ stone, reached, leaves: reached.map((one) => ({ ...boxes.get(one.file), id: one.id })), times, wide: impact, rest });
        // The leaves that a ring goes under move a little; the one the stone falls on, more.
        for (const [file, { x, y, element: one }] of boxes) {
            const off = far({ x, y }), when = file === stone.file ? begin : this.when(this.waves[0], off), own = file === stone.file;
            if (when === null || (!own && !impact)) continue;
            const up = own ? 7 : max(1.6, 4.5 - off / 160), turns = own ? -1.6 : (x < stone.x ? -1 : 1) * .9, options = { id: "pond", delay: when, duration: own ? 900 : 1100, easing: "ease-out" };
            one.animate([{ transform: "none" }, { transform: `translateY(${own ? up : -up}px) rotate(${turns}deg)`, offset: own ? .16 : .24 }, { transform: `translateY(${own ? -up * .4 : up * .45}px) rotate(${-turns * .5}deg)`, offset: .56 }, { transform: "none" }], options);
            for (const { id: name } of [...spots.values()].filter((spot) => spot.file === file)) (drops.get(name) ?? this.start).animate([{ translate: "0 0" }, { translate: `0 ${(own ? up : -up) * this.k}px`, offset: own ? .16 : .24 }, { translate: `0 ${(own ? -up * .4 : up * .45) * this.k}px`, offset: .56 }, { translate: "0 0" }], options);
        }
        if (falls) this.fall(stone, begin);
        if (!impact) {
            // Tadpoles come from the ones that call it, or leave for the ones it calls.
            setTimeout(() => { if (turn === this.turn) Promise.all(ways.filter((way) => way.over.classList.contains("on")).map((way) => swim(this.above, way.d, { speed: 330, size: .7, signal }))); }, begin + 40);
        }
        this.run();
        return { at, last };
    }    /** Without a stone: only some functions and their leaves, and all the rest goes quiet. `steps` says how strongly each function
     *  lights (1 to 4, or 0 as it is), `open` which file somebody reads, `blooms` whether the test of a leaf has to run. */
    light(steps, { open = null, blooms = false } = {}) {
        const { element, drops, ways, spots, boxes, still } = this, files = new Set([...steps.keys()].map((id) => spots.get(id).file)), order = [...steps.keys()];
        this.turn++;
        this.shown = null;
        this.stops?.abort();
        this.stop();
        element.classList.remove("moves");
        element.dataset.asks = "";
        element.classList.toggle("moves", !still);
        element.classList.add("answers");
        const at = (id) => `${still ? 0 : 60 + max(0, order.indexOf(id)) * 110}ms`;
        for (const [id, thing] of [...drops, ["main.flet", this.start]]) {
            thing.style.setProperty("--at", steps.has(id) ? at(id) : "0ms");
            thing.toggleAttribute("data-quiet", !steps.has(id));
            thing.removeAttribute("data-stone");
            if (steps.get(id)) thing.dataset.step = steps.get(id); else delete thing.dataset.step;
            if (thing !== this.start) thing.setAttribute("aria-pressed", "false");
        }
        for (const [file, { element: one }] of boxes) { one.style.setProperty("--at", "0ms"); one.toggleAttribute("data-quiet", !files.has(file)); one.toggleAttribute("data-open", file === open); one.toggleAttribute("data-blooms", blooms && files.has(file)); }
        for (const way of ways) { way.over.classList.remove("on"); way.under.toggleAttribute("data-quiet", true); }
        this.started = performance.now();
        if (still) { this.paint(0); return; }
        this.waves = order.map((id, i) => { const { x, y, half } = boxes.get(spots.get(id).file), from = 60 + i * 110; return { x, y, marks: [[from, half], [from + 1250, half * 1.5]], gaps: [0, 13], strong: .7 / (steps.get(id) || 1), ends: from + 1250, long: 1250 }; });
        this.end = max(...this.waves.map((wave) => wave.ends));
        this.run();
    }
}
