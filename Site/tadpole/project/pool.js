// Water: the canvas of the rings, the stone that falls, and when a ring is where. The inn (scene.js) and Froglet's compiler
// (lake.js) lay their leaves on it.
import { calm, h } from "../dom.js";
import { FLAT } from "./shapes.js";

const { PI, hypot, max, min, exp } = Math;
export const FALL = 300, WAIT = 160, STEP = 600; // the stone falls, the first ring leaves, and one step follows the other

export class Pool {
    constructor(element) {
        Object.assign(this, { element, turn: 0, started: 0, end: 0, waves: [], rest: null, seen: false });
        this.rings = h("canvas", { class: "water-rings", "aria-hidden": "true" });
        this.above = h("svg", { class: "water-above", "aria-hidden": "true" });
    }
    /** Watches the size of the element, and whether somebody can see it. */
    begin() {
        const { element } = this;
        this.draw();
        new ResizeObserver(() => this.draw()).observe(element);
        new IntersectionObserver(([one]) => { this.seen = one.isIntersecting; if (this.seen) this.run(); }).observe(element);
    }
    /** The arrangement for this width, and its scale. Answers whether it is another one than before; null: nothing changed. */
    fit(places) {
        const wide = this.element.clientWidth, place = places(wide);
        if (!wide || wide === this.wide) return null;
        const again = place !== this.place;
        this.element.style.aspectRatio = `${place.w} / ${place.h}`;
        Object.assign(this, { wide, place, k: wide / place.w, sharp: min(2, devicePixelRatio || 1) });
        const box = this.rings.getBoundingClientRect(), own = this.element.getBoundingClientRect();
        this.rings.width = box.width * this.sharp;
        this.rings.height = box.height * this.sharp;
        Object.assign(this, { dx: own.left - box.left, dy: own.top - box.top });
        this.above.setAttribute("viewBox", `0 0 ${place.w} ${place.h}`);
        return again;
    }

    // ---- a stone
    /** When each place is reached: one step after the other, and in a step the nearest first. `reached` are { id, depth, x, y }. */
    times(stone, reached, { still, falls }) {
        const begin = still || !falls ? 0 : FALL, far = (spot) => hypot(spot.x - stone.x, (spot.y - stone.y) / FLAT), at = new Map([[stone.id, begin]]), steps = new Map([[stone.id, 0]]);
        for (let step = 1; step <= 12; step++) {
            const own = reached.filter((one) => one.depth === step).map((one) => ({ ...one, far: far(one) })).sort((a, b) => a.far - b.far), least = own[0]?.far ?? 0, most = own.at(-1)?.far ?? 1;
            for (const one of own) { steps.set(one.id, step); at.set(one.id, still ? 0 : begin + WAIT + (step - 1) * STEP + 260 + 200 * (one.far - least) / max(1, most - least)); }
        }
        return { begin, far, at, steps, last: max(...at.values()) };
    }
    /** The rings of a stone: a large one that is at each place when it lights, and small ones there. `leaves` are what small rings go around. */
    rippling({ stone, reached, leaves, times: { begin, far, at, steps, last }, wide, rest, small = 1 }) {
        this.waves = [];
        const marks = [[begin, 6]];
        for (const one of [...reached].sort((a, b) => at.get(a.id) - at.get(b.id))) { const spot = far(one); if (spot > marks.at(-1)[1]) marks.push([at.get(one.id), spot]); }
        const over = marks.at(-1), end = wide ? [over[0] + 1300, over[1] + 190] : [begin + 1500, 150];
        this.waves.push({ x: stone.x, y: stone.y, marks: wide ? [...marks, end] : [marks[0], end], gaps: [0, 30, 56, 92, 134], strong: wide ? 1 : .8, ends: end[0], long: end[0] - over[0] });
        if (wide) for (const { id, x, y, half } of leaves) { const when = at.get(id); this.waves.push({ x, y, marks: [[when, half], [when + 1250, half * 1.62]], gaps: [0, 13], strong: small * .8 / (.6 + steps.get(id) * .4), ends: when + 1250, long: 1250 }); }
        this.rest = rest ? { ...rest, from: end[0] - 1000 } : null;
        this.end = max(...this.waves.map((wave) => wave.ends), last);
    }
    /** When the first ring of a wave is that far, or null. */
    when({ marks }, off) {
        for (let i = 1; i < marks.length; i++) if (off <= marks[i][1]) { const [[t0, r0], [t1, r1]] = [marks[i - 1], marks[i]]; return t0 + (t1 - t0) * max(0, off - r0) / max(1, r1 - r0); }
        return null;
    }
    fall({ x, y }, lands, size = 1) {
        const play = (thing, frames, options) => { this.above.append(thing); return thing.animate(frames, { id: "pond", fill: "both", ...options }).finished.catch(() => {}).finally(() => thing.remove()); };
        play(h("g", { class: "stone" }, h("path", { d: "M-13 3C-14-6-6-11 3-10S15-3 13 4 4 10-3 10-12 9-13 3Z", fill: "#33473C" }), h("path", { d: "M-7-4C-4-8 3-8 7-5", fill: "none", stroke: "#7D9285", "stroke-width": 2, "stroke-linecap": "round" })),
            [{ transform: `translate(${x + 26}px, ${y - 190}px) rotate(-50deg) scale(${size})`, opacity: 0 }, { transform: `translate(${x + 22}px, ${y - 160}px) rotate(-44deg) scale(${size})`, opacity: 1, offset: .14 }, { transform: `translate(${x}px, ${y}px) rotate(20deg) scale(${size})`, opacity: 1 }], { duration: lands, easing: "cubic-bezier(.45, .05, .9, .6)" });
        // It meets the water: one ring over the leaf, and drops.
        const meets = h("ellipse", { cx: x, cy: y, rx: 40 * size, ry: 40 * size * FLAT, class: "splash-ring", style: { "transform-origin": `${x}px ${y}px` } });
        play(meets, [{ transform: "scale(.3)", opacity: 0 }, { transform: "scale(.55)", opacity: .9, offset: .16 }, { transform: "scale(1.75)", opacity: 0 }], { delay: lands, duration: 620, easing: "ease-out" });
        for (let i = 0; i < 7; i++) {
            const side = (i - 3) / 3, high = (26 + (i % 2) * 15) * size, wide = (side * 44 + (i % 2) * 5) * size;
            play(h("circle", { r: (2.2 + (i % 3) * .7) * size, class: "splash" }), [{ transform: `translate(${x}px, ${y}px)`, opacity: 0 }, { transform: `translate(${x + wide * .16}px, ${y - high * .5}px)`, opacity: 1, offset: .1, easing: "ease-out" }, { transform: `translate(${x + wide * .62}px, ${y - high}px)`, opacity: 1, offset: .46, easing: "ease-in" }, { transform: `translate(${x + wide}px, ${y + 14 * size}px)`, opacity: 0 }], { delay: lands, duration: 560 });
        }
    }
    /** Does f when the stone meets the water: with the rings, or by the clock when nobody is looking at them. */
    lands(at, f) {
        const once = () => { clearTimeout(this.falling); this.landing = null; f(); };
        if (at === 0) { once(); return; }
        this.landing = { at, once };
        this.falling = setTimeout(once, at + 40);
    }
    /** Nothing moves any more: what was falling or spreading is gone. */
    stop() {
        clearTimeout(this.falling);
        this.landing = null;
        for (const one of this.element.getAnimations({ subtree: true })) if (one.id === "pond") one.cancel();
        Object.assign(this, { waves: [], rest: null, end: 0 });
    }
    get still() { return calm.matches; }

    // ---- the water
    run() {
        if (this.runs || !this.seen) return;
        this.runs = true;
        const step = () => {
            const now = performance.now() - this.started;
            if (this.landing && now >= this.landing.at) this.landing.once();
            this.paint(now);
            if (this.seen && now < this.end) { requestAnimationFrame(step); return; }
            this.runs = false;
        };
        requestAnimationFrame(step);
    }
    /** The rings as they are at a moment: thin lines in three arcs, which part and grow pale as they go out. */
    paint(now) {
        const pen = this.rings.getContext("2d"), k = this.k * this.sharp;
        pen.setTransform(1, 0, 0, 1, 0, 0);
        pen.clearRect(0, 0, this.rings.width, this.rings.height);
        pen.setTransform(k, 0, 0, k, this.dx * this.sharp, this.dy * this.sharp);
        pen.lineCap = "round";
        const thin = this.place.w < 500 ? .8 : 1, ring = (x, y, r, from, open) => { for (let part = 0; part < 3; part++) { pen.beginPath(); pen.ellipse(x, y, r, r * FLAT, 0, from + part * 2 * PI / 3 + open / 2, from + (part + 1) * 2 * PI / 3 - open / 2); pen.stroke(); } };
        // Three rings stay around the leaf where the stone fell.
        const { rest } = this, here = rest ? min(1, max(0, (now - rest.from) / 900)) : 0;
        if (here > 0) [12, 27, 46].forEach((off, n) => { pen.strokeStyle = `rgba(17, 128, 114, ${(here * [.34, .22, .12][n]).toFixed(3)})`; pen.lineWidth = (2 - n * .3) * thin; ring(rest.x, rest.y, rest.half + off * (rest.size ?? 1), n * 1.9, .24 + n * .1); });
        for (const [w, wave] of this.waves.entries()) {
            const { marks } = wave, last = marks.at(-1);
            if (now < marks[0][0] || now > last[0]) continue;
            let i = 1;
            while (marks[i][0] < now) i++;
            const [[t0, r0], [t1, r1]] = [marks[i - 1], marks[i]], front = r0 + (r1 - r0) * (now - t0) / max(1, t1 - t0), dies = min(1, (last[0] - now) / min(wave.long, 900));
            wave.gaps.forEach((gap, n) => {
                const r = front - gap;
                if (r < 5) return;
                const strong = wave.strong * dies * exp(-n * .42) * (w === 0 ? 1 / (1 + r / 620) : 1);
                if (strong < .02) return;
                pen.strokeStyle = `rgba(17, 128, 114, ${(strong * .72).toFixed(3)})`;
                pen.lineWidth = ((w === 0 ? 2.7 : 2) - n * .32) * thin;
                ring(wave.x, wave.y, r, n * 1.9 + w * .7, min(.5, .1 + r / 900));
            });
        }
    }
}
