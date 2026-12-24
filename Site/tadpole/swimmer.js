// The tadpole that carries things: along a wire when the program runs, and from a pin to its line of code when a gesture
// writes there. It swims in one drawing laid over the whole stage, so it can cross from the graph to the code.
import { calm, h } from "./dom.js";
const { sin, cos, atan2, hypot, min, max } = Math;

/** A shape that is thick at its head and thin at its end, through points. */
function tail(points, widths) {
    const left = [], right = [];
    points.forEach(([x, y], i) => {
        const [ax, ay] = points[max(0, i - 1)], [bx, by] = points[min(points.length - 1, i + 1)], long = hypot(bx - ax, by - ay) || 1, wide = widths[i] / 2;
        left.push([x - (by - ay) / long * wide, y + (bx - ax) / long * wide]);
        right.unshift([x + (by - ay) / long * wide, y - (bx - ax) / long * wide]);
    });
    const all = [...left, ...right], middle = (a, b) => `${((a[0] + b[0]) / 2).toFixed(1)},${((a[1] + b[1]) / 2).toFixed(1)}`;
    let d = `M${middle(all.at(-1), all[0])}`;
    all.forEach((point, i) => (d += `Q${point[0].toFixed(1)},${point[1].toFixed(1)} ${middle(point, all[(i + 1) % all.length])}`));
    return d + "Z";
}

/** One tadpole in an SVG. `size` 1 is about 40 pixels long. */
export function tadpole(svg, size = .62) {
    const wave = h("path", { fill: "#6FAE33" }), body = h("g", {}, wave, h("ellipse", { rx: 13, ry: 10.5, fill: "#86C440" }), h("circle", { cx: 4.4, cy: -5.4, r: 5.6, fill: "#FFD25A" }), h("rect", { x: 3.2, y: -8.2, width: 5, height: 5, rx: .9, fill: "#173D2B" }), h("circle", { cx: 7, cy: -7.2, r: .8, fill: "#fff" }));
    const all = h("g", { class: "tadpole-swims" }, body);
    let clock = 0;
    const put = (x, y, angle, dt = .016, strength = 1) => {
        clock += dt;
        const points = Array.from({ length: 7 }, (_, i) => [-7 - i * 5.2, sin(clock * 17 - i * .95) * i * 1.2 * strength]);
        wave.setAttribute("d", tail(points, [13, 11, 9, 7, 5.4, 3.8, 2.2]));
        // It never swims on its back: going left, it is turned over.
        all.setAttribute("transform", `translate(${x.toFixed(1)} ${y.toFixed(1)}) rotate(${(angle * 180 / Math.PI).toFixed(1)}) scale(${size} ${cos(angle) < -.05 ? -size : size})`);
    };
    svg.append(all);
    return { put, element: all, remove: () => all.remove() };
}

/**
 * Swims along a path of the drawing and answers when it is there. `speed` is in pixels a second, `onmove(x, y, part)` hears
 * each step, and `signal` stops it; the way lasts `least` seconds at least. Somebody who asks for less motion gets the end at once.
 */
export function swim(svg, d, { speed = 620, size = .62, least = .16, onmove, signal, fish = null, ease = true } = {}) {
    const path = h("path", { d, fill: "none", stroke: "none" });
    svg.append(path);
    const long = path.getTotalLength(), at = (l) => path.getPointAtLength(max(0, min(long, l)));
    const own = fish ?? tadpole(svg, size), end = () => { path.remove(); if (!fish) own.remove(); };
    if (calm.matches || long < 1) { const last = at(long); onmove?.(last.x, last.y, 1); end(); return Promise.resolve(true); }
    const lasts = max(least, long / speed);
    return new Promise((done) => {
        let started = 0, last = 0;
        const step = (now) => {
            if (signal?.aborted) { end(); return done(false); }
            started ||= now;
            const t = min(1, (now - started) / 1000 / lasts), part = ease ? t * t * (3 - 2 * t) : t, l = part * long;
            const point = at(l), back = at(l - 3), front = at(l + 3);
            own.put(point.x, point.y, atan2(front.y - back.y, front.x - back.x), min(.05, (now - (last || now)) / 1000));
            last = now;
            onmove?.(point.x, point.y, part);
            if (t < 1) requestAnimationFrame(step); else { end(); done(true); }
        };
        requestAnimationFrame(step);
    });
}
