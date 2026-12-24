// The shapes of the pond, as paths: a leaf, the name of a function on it, a line from one function to another. Nothing here
// touches the page: .work/pond/draft.mjs looks for the lines that cross no name, and draws the pond without a browser.
const { cos, sin, PI, hypot, abs, min, max } = Math;
const n = (value) => +value.toFixed(1);

/** A leaf seen a little from the side: x, y, half its width, and where its notch is. */
export const FLAT = .8;
export function leaf([x, y, wide, turn]) {
    const high = wide * FLAT, open = .17, at = (angle, far = 1) => `${n(x + cos(angle) * wide * far)},${n(y + sin(angle) * high * far)}`;
    const shape = `M${at(turn, .16)}Q${at(turn + open * 1.25, .6)} ${at(turn + open)}A${n(wide)},${n(high)} 0 1 1 ${at(turn - open)}Q${at(turn - open * .35, .6)} ${at(turn, .16)}Z`;
    // The veins leave the bottom of the notch, and fork before the edge.
    const count = wide > 74 ? 9 : wide > 58 ? 8 : 7;
    const veins = Array.from({ length: count }, (_, i) => { const angle = turn + .62 + (i * (2 * PI - 1.24)) / (count - 1), lean = (i - (count - 1) / 2) * .018; return `M${at(angle, .22)}Q${at(angle + lean, .5)} ${at(angle + lean * 2, .68)}M${at(angle + lean * 2, .68)}L${at(angle + lean * 2 - .1, .87)}M${at(angle + lean * 2, .68)}L${at(angle + lean * 2 + .1, .87)}`; }).join("");
    return { shape, veins, edge: (from, to, far) => `M${at(turn + from, far)}A${n(wide * far)},${n(high * far)} 0 ${to - from > PI ? 1 : 0} 1 ${at(turn + to, far)}` };
}

/** The room a name takes: JetBrains Mono gives .6 of its size to every letter. */
export const pill = (name, [x, y], { letters, pad, tall }) => ({ x, y, w: (name.length * letters * .6 + pad * 2) / 2, h: tall / 2 });

/** A line from a function to the one it calls. It leaves the edge of a name, bends, and ends on the edge of the other. */
export function line(from, to, bend) {
    const long = hypot(to.x - from.x, to.y - from.y) || 1, [one, two] = Array.isArray(bend) ? bend : [bend, bend], across = { x: -(to.y - from.y) / long, y: (to.x - from.x) / long };
    const a = { x: from.x + (to.x - from.x) / 3 + across.x * one, y: from.y + (to.y - from.y) / 3 + across.y * one }, b = { x: from.x + (to.x - from.x) * 2 / 3 + across.x * two, y: from.y + (to.y - from.y) * 2 / 3 + across.y * two };
    const start = edge(from, a, 1), end = edge(to, b, 4.5);
    return { d: `M${n(start.x)},${n(start.y)}C${n(a.x)},${n(a.y)} ${n(b.x)},${n(b.y)} ${n(end.x)},${n(end.y)}`, start, a, b, end };
}
/** Where the way from the middle of a name to a place leaves the name, `off` further. A name has round ends. */
function edge({ x, y, w, h }, to, off) {
    const dx = to.x - x, dy = to.y - y, long = hypot(dx, dy) || 1, ux = dx / long, uy = dy / long, flat = max(0, w - h);
    // Through the flat side, or through one of the two round ends.
    let far = abs(uy) > .001 ? h / abs(uy) : Infinity;
    if (abs(ux * far) > flat) { const side = Math.sign(ux) * flat, along = side * ux, away = side * side - h * h; far = along + Math.sqrt(max(0, along * along - away)); }
    return { x: x + ux * (far + off), y: y + uy * (far + off) };
}
export const onLine = ({ start, a, b, end }, t) => { const u = 1 - t, mix = (key) => u * u * u * start[key] + 3 * u * u * t * a[key] + 3 * u * t * t * b[key] + t * t * t * end[key]; return { x: mix("x"), y: mix("y") }; };

/** A closed line around points, with no corner. */
export function shore(points) {
    const count = points.length, at = (i) => points[(i + count) % count];
    return points.map((_, i) => { const [p0, p1, p2, p3] = [at(i - 1), at(i), at(i + 1), at(i + 2)], c = (k) => `${n(p1[k] + (p2[k] - p0[k]) / 6)}`, e = (k) => `${n(p2[k] - (p3[k] - p1[k]) / 6)}`; return `${i === 0 ? `M${n(p1[0])},${n(p1[1])}` : ""}C${c(0)},${c(1)} ${e(0)},${e(1)} ${n(p2[0])},${n(p2[1])}`; }).join("") + "Z";
}
export const between = (value, low, high) => min(high, max(low, value));
