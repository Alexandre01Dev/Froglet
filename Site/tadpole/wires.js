// The way of a wire, from the pin it leaves to the pin it reaches, as the `d` of an SVG path. It goes round the nodes that
// stand between them: a wire that would pass behind one takes the empty line above or under it.
const { abs, max, min } = Math;
const num = (n) => +n.toFixed(1);

/** A line with round corners through points: [[x, y], …]. */
export function rounded(points, radius = 14) {
    const p = points.filter((point, i) => i === 0 || abs(point[0] - points[i - 1][0]) + abs(point[1] - points[i - 1][1]) > .5);
    let d = `M${num(p[0][0])},${num(p[0][1])}`;
    for (let i = 1; i < p.length - 1; i++) {
        const [a, b, c] = [p[i - 1], p[i], p[i + 1]], before = Math.hypot(b[0] - a[0], b[1] - a[1]), after = Math.hypot(c[0] - b[0], c[1] - b[1]);
        const r = min(radius, before / 2, after / 2), from = [b[0] - (b[0] - a[0]) / before * r, b[1] - (b[1] - a[1]) / before * r], to = [b[0] + (c[0] - b[0]) / after * r, b[1] + (c[1] - b[1]) / after * r];
        d += `L${num(from[0])},${num(from[1])}Q${num(b[0])},${num(b[1])} ${num(to[0])},${num(to[1])}`;
    }
    const end = p.at(-1);
    return `${d}L${num(end[0])},${num(end[1])}`;
}

const curve = (a, b, reach) => `M${num(a.x)},${num(a.y)}C${num(a.x + reach)},${num(a.y)} ${num(b.x - reach)},${num(b.y)} ${num(b.x)},${num(b.y)}`;
const onCurve = (a, b, reach, t) => {
    const u = 1 - t, [p, q, r, s] = [u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t];
    return [p * a.x + q * (a.x + reach) + r * (b.x - reach) + s * b.x, p * a.y + q * a.y + r * b.y + s * b.y];
};

/** The place of a pin on the drawing. */
export const pinAt = (node, pin) => ({ x: node.x + node.pins[pin].x, y: node.y + node.pins[pin].y });

/** The way of one wire. `lane` keeps apart the wires that share an empty line: the ways out of a node go one inside the other. */
export function wayOf(wire, nodes, lane = 0) {
    const a = pinAt(wire.from, wire.out), b = pinAt(wire.to, wire.into), from = wire.from, to = wire.to;
    const box = (node) => ({ left: node.x, top: node.y, right: node.x + node.w, bottom: node.y + node.h });
    const A = box(from), B = box(to), all = nodes.map(box);
    // Of several ways, the one that meets the fewest boxes, then the shortest.
    const weigh = (points, most = Infinity) => {
        let sum = 0;
        for (let i = 1; i < points.length && sum < most; i++) {
            const [x1, y1] = points[i - 1], [x2, y2] = points[i], left = min(x1, x2), right = max(x1, x2), top = min(y1, y2), bottom = max(y1, y2);
            sum += (right - left + bottom - top) * .12;
            for (const one of all) if (right > one.left - 5 && left < one.right + 5 && bottom > one.top - 5 && top < one.bottom + 5) sum += right > one.left + 2 && left < one.right - 2 && bottom > one.top + 2 && top < one.bottom - 2 ? 100 : 10;
        }
        return sum;
    };
    const lightest = (ways) => {
        let best = ways[0][0], least = Infinity;
        for (const [points, price] of ways) { const weight = weigh(points, least) + price; if (weight < least - .01) { best = points; least = weight; } }
        return best;
    };
    if (wire.kind === "loop") {
        const held = nodes.filter((node) => node === from || (node.start >= to.start && node.end <= to.end && node !== to)).map(box), own = 18 + lane * 6, near = b.x - own, last = [[near, b.y], [b.x, b.y]], ways = [];
        const rights = [a.x + 18, ...all.filter((one) => one.right >= a.x).map((one) => one.right + 12 + lane * 4)];
        if (to.over) {
            // Over the loop and all it holds, and down beside the box where it began.
            const ceiling = min(B.top, ...held.map((one) => one.top)), highs = [[ceiling - 18 - lane * 6, 0], [min(...all.map((one) => one.top)) - 18 - lane * 6, 0], [ceiling - 8, 9]];
            for (const [high, price] of highs) for (const right of rights) ways.push([[[a.x, a.y], [right, a.y], [right, high], [near, high], ...last], price + (right - a.x) * .12]);
            return rounded(lightest(ways), 20);
        }
        // Under everything the loop holds, then up beside the box where it began. When the body goes further left than that box:
        // round the body, and by the empty line above it.
        // An empty line can be narrow: close to a box, at a price.
        const floor = max(B.bottom, ...held.map((one) => one.bottom)), lows = [[floor + 17 + lane * 7, 0], [max(...all.map((one) => one.bottom)) + 17 + lane * 7, 0], [floor + 6, 9]];
        const lines = all.flatMap((one) => [[one.top - 20 - lane * 7, 0], [one.top - 7, 9]]);
        // Beside each box: in the middle of the place between two, or left of the first one.
        const lefts = all.map((one) => {
            const before = all.filter((other) => other.right <= one.left && other.right > one.left - 60 && other.bottom > one.top && other.top < one.bottom);
            return before.length > 0 ? (max(...before.map((other) => other.right)) + one.left) / 2 + lane * 5 : one.left - 8 - own;
        });
        for (const [low, price] of lows) {
            const first = lightest(rights.map((right) => [[[a.x, a.y], [right, a.y], [right, low]], (right - a.x) * .12]));
            ways.push([[...first, [near, low], ...last], price]);
            for (const left of new Set(lefts)) for (const [line, more] of lines) if (line < low) ways.push([[...first, [left, low], [left, line], [near, line], ...last], price + more + (abs(first[1][0] - left) < 22 ? 40 : 0)]);
        }
        return rounded(lightest(ways), 16);
    }
    const others = nodes.filter((node) => node !== from && node !== to).map(box), dx = b.x - a.x, run = wire.kind === "run", along = lane * 6;
    // How far from its boxes a wire turns: the values close to them, the run order outside.
    const comes = run ? 18.5 + lane * 2.5 : 8 + lane * 3.5, leaves = run ? max(7, 22 - lane * 5) : comes;
    // By an empty line between the boxes: down to it beside the box it leaves, or further when another box is in the way, and
    // from it to the other end in the same manner. Where two boxes stand close, it turns nearer to its own.
    const rights = [[a.x + leaves, 0], [a.x + leaves / 2, 5], ...others.filter((one) => one.right > a.x).map((one) => [one.right + 10 + lane * 3, 4])], lefts = [[b.x - comes, 0], [b.x - comes / 2, 5], ...others.filter((one) => one.left < b.x).map((one) => [one.left - 10 - lane * 3, 4])];
    const round = (rows) => rounded(lightest(rows.map(([y, price]) => {
        const down = lightest(rights.map(([x, more]) => [[[a.x, a.y], [x, a.y], [x, y]], more + abs(x - b.x) * .12])), up = lightest(lefts.map(([x, more]) => [[[x, y], [x, b.y], [b.x, b.y]], more + abs(x - a.x) * .12]));
        return [[...down, ...up], price + (down[1][0] === rights[0][0] ? 0 : 4) + (up[0][0] === lefts[0][0] ? 0 : 4)];
    })));
    const edges = others.flatMap((one) => [[one.top - 11 - along, 0], [one.bottom + 11 + along, 0], [one.top - 6, 9], [one.bottom + 6, 9]]);
    if (dx >= 20 || (dx >= 6 && B.top < A.bottom && A.top < B.bottom)) {
        const reach = min(max(dx * .5, 20), 92);
        let met = false;
        for (let i = 1; i < 24 && !met; i++) {
            const [x, y] = onCurve(a, b, reach, i / 24);
            met = others.some((one) => x > one.left + 2 && x < one.right - 2 && y > one.top + 2 && y < one.bottom - 2);
        }
        // A value goes above the boxes rather than under them, where the run order turns. The second way out of a box goes under
        // what the first one holds: they do not cross.
        return met ? round(edges.map(([y, price]) => [y, price + ((!run && y > max(a.y, b.y)) || (run && lane > 0 && y < a.y) ? 16 + lane * 14 : 0)])) : curve(a, b, reach);
    }
    // Back to the left, on another line.
    const [low, high] = B.top >= A.bottom + 6 ? [A.bottom, B.top] : [B.bottom, A.top];
    if (high < low + 6) return round([[max(A.bottom, B.bottom) + 14 + along, 0], ...edges]);
    const rows = [[(low + high) / 2 + along * (run ? -1 : 1), 0], [low + 13 + along, 0], [high - 11 - along, 0], ...edges].filter(([y]) => y > low + 4 && y < high - 4);
    return round(rows.length > 0 ? rows : [[(low + high) / 2, 0]]);
}
