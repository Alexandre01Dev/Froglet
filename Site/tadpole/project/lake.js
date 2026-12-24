// Froglet's compiler, seen from above: 225 leaves, one for each file, as large as what it holds, near the others of its folder.
// The leaves are too many for elements of the page: they are drawn in a canvas. One presses a leaf, or takes its name in the
// list beside. The stone, its rings and pond's answers are those of the inn; here they follow the `import` lines.
import { h } from "../dom.js";
import { Pool } from "./pool.js";
import { FLAT, leaf } from "./shapes.js";

const { hypot, max, min, round, sqrt } = Math;
const GREENS = [["#DBEFC2", "#B6D88C", "#558022"], ["#CFECD6", "#9DD0AE", "#2A7850"], ["#ECEDBA", "#CDD17F", "#726F12"], ["#C8E8E1", "#92CABF", "#17756A"], ["#E4EDDC", "#C5D6B7", "#64785C"]];
const rgb = (hex) => [1, 3, 5].map((at) => parseInt(hex.slice(at, at + 2), 16)), mix = (a, b, part) => a.map((one, i) => round(one + (b[i] - one) * part)), PAPER = rgb("#FBFCF9"), INK = rgb("#15261D");
/** What lights, by step: from the ones that import it to the farthest. */
const LIT = { impact: ["#15261D", "#118072", "#5FB5A7", "#9BD3C9", "#C9E7E1"].map(rgb), calls: ["#15261D", "#EBA143"].map(rgb) };
const RIM = { impact: ["#15261D", "#0C6457", "#4A9F91", "#82C1B5", "#ABD5CD"].map(rgb), calls: ["#15261D", "#C67A1C"].map(rgb) };

export class Lake extends Pool {
    constructor(element, { pond, data, say, onpick }) {
        super(element);
        Object.assign(this, { pond, data, onpick, answer: null, over: null });
        this.folders = [...new Set(data.files.map(([path]) => (path.includes("/") ? path.split("/")[0] : "")))];
        this.sheet = h("canvas", { class: "lake-leaves", role: "img", "aria-label": say.lake });
        this.names = h("svg", { class: "lake-names", "aria-hidden": "true" });
        this.flag = h("i", { class: "lake-flag", "aria-hidden": "true" });
        this.name = h("i", { class: "lake-flag stone", "aria-hidden": "true" });
        element.replaceChildren(this.rings, this.sheet, this.names, this.name, this.flag, this.above);
        const at = (event) => { const box = element.getBoundingClientRect(); return this.nearest((event.clientX - box.left) / this.k, (event.clientY - box.top) / this.k, event.pointerType === "touch" ? 20 : 7); };
        element.addEventListener("pointermove", (event) => { if (event.pointerType !== "touch") this.point(at(event)); });
        element.addEventListener("pointerleave", () => this.point(null));
        element.addEventListener("click", (event) => { const one = at(event); if (one) onpick(one.id); });
        this.begin();
    }
    draw() {
        const again = this.fit((wide) => (wide < 520 ? this.data.tall : wide < 800 ? this.data.middle : this.data.wide)), { place, sheet, names, data, folders } = this;
        if (again === null) return;
        sheet.width = round(this.wide * this.sharp);
        sheet.height = round(this.wide * place.h / place.w * this.sharp);
        if (again) {
            names.setAttribute("viewBox", `0 0 ${place.w} ${place.h}`);
            const small = place.w < 500;
            this.spots = new Map(data.files.map(([path, lines], i) => {
                const x = place.spots[i * 2], y = place.spots[i * 2 + 1], half = max(3.4 * place.size / .6, place.size * sqrt(lines)), folder = path.includes("/") ? path.split("/")[0] : "", [fill, rim] = GREENS[folders.indexOf(folder) % GREENS.length].map(rgb), { shape, veins } = leaf([x, y, half, (i * 2.4) % 6.28]);
                return [path, { id: path, x, y, half, fill, rim, shape: new Path2D(shape), veins: half > (small ? 13 : 20) ? new Path2D(veins) : null }];
            }));
            const size = small ? 13 : place.w < 700 ? 15 : 17;
            this.labels = Object.entries(place.names).map(([folder, [x, y]]) => ({ left: x - folder.length * size * .29, right: x + folder.length * size * .29, top: y - size * .8, low: y + size * .25 }));
            names.replaceChildren(...Object.entries(place.names).map(([folder, [x, y]]) => { const one = document.createElementNS("http://www.w3.org/2000/svg", "text"); one.setAttribute("x", x); one.setAttribute("y", y); one.setAttribute("class", "folder"); one.style.setProperty("--deep", GREENS[folders.indexOf(folder) % GREENS.length][2]); one.style.setProperty("--folders", `${size}px`); one.textContent = folder; return one; }));
        }
        if (this.answer) this.show({ ...this.answer.asked, falls: false, moves: false }); else { this.paint(0); this.leaves(0); }
    }
    nearest(x, y, room) {
        let best = null, least = room;
        for (const one of this.spots.values()) { const off = hypot(x - one.x, (y - one.y) / FLAT) - one.half; if (off < least) { least = off; best = one; if (off < 0) break; } }
        return best;
    }
    /** The name of a file, while the mouse is on its leaf. */
    point(one) {
        if (this.over === one) return;
        this.over = one;
        this.element.style.cursor = one ? "pointer" : "";
        this.put(this.flag, one && one.id !== this.answer?.asked.id ? one : null);
    }
    /** Puts a name beside its leaf: over it, or under it, or at its side, where it hides no name of a folder. */
    put(flag, one) {
        flag.classList.toggle("here", Boolean(one));
        if (!one) return;
        flag.textContent = one.id.split("/").at(-1);
        const { place, k, labels } = this, w = flag.offsetWidth / k, tall = flag.offsetHeight / k, { x, y, half } = one, up = half * FLAT + 5;
        const inside = ([left, top]) => [min(place.w - w - 2, max(2, left)), min(place.h - tall - 2, max(2, top))], hides = ([left, top]) => labels.reduce((sum, label) => sum + max(0, min(left + w, label.right) - max(left, label.left)) * max(0, min(top + tall, label.low) - max(top, label.top)), 0);
        const [left, top] = [[x - w / 2, y - up - tall], [x - w / 2, y + up], [x + half + 6, y - tall / 2], [x - half - 6 - w, y - tall / 2]].map(inside).sort((a, b) => hides(a) - hides(b))[0];
        flag.style.left = `${left / place.w * 100}%`;
        flag.style.top = `${top / place.h * 100}%`;
    }

    /** Shows the answer of a question, as the inn does (scene.js). */
    show({ command, id, results, falls = true, moves = true }) {
        if (!this.spots) this.draw(); // it has just come into the page
        const { spots } = this, stone = spots.get(id), still = this.still || !moves;
        this.turn++;
        this.stop();
        const reached = results.map(({ symbol, depth = 1 }) => ({ ...spots.get(symbol.id), depth })), times = this.times(stone, reached, { still, falls }), { begin, at, steps, last } = times, impact = command === "impact";
        // Each file has one line: to the nearest of those it was reached by.
        const by = new Map();
        for (const { src, dst } of this.pond.links) {
            const [near, away] = command === "calls" ? [src.id, dst.id] : [dst.id, src.id], a = steps.get(near), b = steps.get(away);
            if (a === undefined || !(b > 0) || b !== a + 1 || (!impact && near !== id)) continue;
            const from = spots.get(near), to = spots.get(away), long = hypot(to.x - from.x, to.y - from.y);
            if (!by.has(away) || long < by.get(away).long) by.set(away, { from, to, long, step: b, leaves: at.get(near) + 30, comes: max(at.get(near) + 200, at.get(away)) });
        }
        this.answer = { asked: { command, id, results }, stone, steps, at, begin, still, lines: [...by.values()].sort((a, b) => b.step - a.step), settles: last + 1500, colours: impact || command === "uses" ? "impact" : "calls" };
        this.point(null);
        this.put(this.name, null);
        this.started = performance.now();
        const size = this.place.w < 500 ? .55 : .8, rest = { x: stone.x, y: stone.y, half: stone.half, size };
        if (still) { this.rest = { ...rest, from: -900 }; this.end = 0; this.paint(0); this.leaves(Infinity); this.put(this.name, stone); return { at, last }; }
        // Every leaf that is reached would have its rings: with two hundred of them, only the first ones do.
        this.rippling({ stone, reached, leaves: reached.filter((one) => one.depth === 1).slice(0, 60), times, wide: impact, rest, small: .8 });
        this.end = max(this.end, this.answer.settles);
        if (falls) this.fall(stone, begin, size);
        this.lands(begin, () => this.put(this.name, stone));
        this.run();
        return { at, last };
    }
    paint(now) {
        super.paint(now);
        if (this.answer && (now <= this.answer.settles || !this.settled)) this.leaves(now);
    }
    /** The leaves and the lines between them, as they are at a moment. */
    leaves(now) {
        const { sheet, answer, spots, place } = this, pen = sheet.getContext("2d"), k = this.k * this.sharp, wave = this.waves[0], small = place.w < 500;
        this.settled = !answer || now >= answer.settles;
        pen.setTransform(1, 0, 0, 1, 0, 0);
        pen.clearRect(0, 0, sheet.width, sheet.height);
        pen.lineJoin = pen.lineCap = "round";
        const dims = answer ? min(1, max(0, (now - answer.begin) / 420)) : 0;
        for (const one of spots.values()) {
            let { fill, rim } = one, move = 0, veins = .75;
            if (answer) {
                const step = answer.steps.get(one.id), lit = step === undefined ? 0 : min(1, max(0, (now - answer.at.get(one.id)) / 260));
                [fill, rim] = [mix(fill, PAPER, .62 * dims), mix(rim, PAPER, .6 * dims)];
                if (lit > 0) { const n = min(step, LIT[answer.colours].length - 1); [fill, rim] = [mix(fill, LIT[answer.colours][n], lit), mix(rim, RIM[answer.colours][n], lit)]; veins = .75 - .45 * lit; } else veins -= .4 * dims;
                if (wave && answer.asked.command === "impact") {
                    // The water lifts it when the first ring goes under.
                    const when = one === answer.stone ? answer.begin : this.when(wave, hypot(one.x - answer.stone.x, (one.y - answer.stone.y) / FLAT)), t = when === null ? -1 : (now - when) / 1000;
                    if (t > 0 && t < 1.2) move = (one === answer.stone ? 3 : -2.4) * Math.sin(t * 7.2) * Math.exp(-t * 3.2);
                }
            }
            pen.setTransform(k, 0, 0, k, 0, move * k);
            pen.fillStyle = "rgba(14, 107, 93, .09)";
            pen.translate(0, small ? 1.6 : 2.6);
            pen.fill(one.shape);
            pen.setTransform(k, 0, 0, k, 0, move * k);
            pen.fillStyle = `rgb(${fill})`;
            pen.fill(one.shape);
            pen.strokeStyle = `rgb(${rim})`;
            pen.lineWidth = min(2.2, .7 + one.half / 30) * (small ? .8 : 1);
            pen.stroke(one.shape);
            if (one.veins) { pen.globalAlpha = veins; pen.lineWidth = (.7 + one.half / 70) * (small ? .8 : 1); pen.stroke(one.veins); pen.globalAlpha = 1; }
        }
        if (!answer) return;
        pen.setTransform(k, 0, 0, k, 0, 0);
        const [ink] = answer.colours === "calls" ? ["217, 129, 26"] : ["17, 128, 114"];
        for (const { from, to, long, step, leaves, comes } of answer.lines) {
            const t = min(1, max(0, (now - leaves) / max(1, comes - leaves)));
            if (t === 0) continue;
            // A little to one side, always the same one, and only as far as it has come.
            const bend = min(34, long * .13) * ((to.x + to.y) % 2 ? 1 : -1), cx = (from.x + to.x) / 2 - (to.y - from.y) / long * bend, cy = (from.y + to.y) / 2 + (to.x - from.x) / long * bend, u = 1 - t, mx = from.x * u + cx * t, my = from.y * u + cy * t;
            pen.strokeStyle = `rgba(${ink}, ${[0, .62, .3, .2, .14][min(step, 4)]})`;
            pen.lineWidth = [0, 1.3, .9, .8, .7][min(step, 4)] * (small ? .75 : 1);
            pen.beginPath();
            pen.moveTo(from.x, from.y);
            pen.quadraticCurveTo(mx, my, from.x * u * u + 2 * cx * u * t + to.x * t * t, from.y * u * u + 2 * cy * u * t + to.y * t * t);
            pen.stroke();
        }
        // The leaf where the stone fell stays over the lines that leave it: dark when it is small, with a dark edge when it is large.
        const { stone } = answer, large = stone.half > (small ? 11 : 16);
        if (now < answer.begin) return;
        pen.fillStyle = `rgb(${large ? stone.fill : INK})`;
        pen.fill(stone.shape);
        if (!large) return;
        pen.strokeStyle = `rgb(${stone.rim})`;
        pen.lineWidth = (.7 + stone.half / 70) * (small ? .8 : 1);
        if (stone.veins) pen.stroke(stone.veins);
        pen.strokeStyle = `rgb(${INK})`;
        pen.lineWidth = small ? 2 : 2.8;
        pen.stroke(stone.shape);
    }
}
