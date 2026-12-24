// Where the nodes stand. The run order goes from left to right, like a line of text: it starts a new line when the place is
// too narrow. The nodes that give a value stand on the left of the one that asks for it, lower, so that the run order passes
// well above them. The body of a loop stands beside its loop, the way back passes over both, and what comes after stands under
// the body; when the place is too narrow, the body stands under its loop and the way back goes round it.
//
// Several ways to break the lines are tried, and the one with the shortest wires stays.
const HEAD = 32, HEAD_TWO = 48, ROW = 30, EXIT = 26, FOOT = 7;
const GAP = 42, LINE = 40, DROP = 46, STACK = 18, BESIDE = 4, OVER = 24;

/** The size of a node and the place of its pins. `measure(text, kind)` gives the width of a text: title, code, label or field. */
export function sizeNode(node, measure) {
    const rows = [], left = [], right = [];
    const field = (pin) => Math.min(216, Math.max(32, measure(pin.text, "field") + 19)) + (pin.choices ? 15 : 0);
    const pill = (name) => measure(name, "field") + 19;
    for (const pin of node.inputs) {
        const name = pin.name ? measure(pin.name, "label") + 8 : 0;
        left.push({ pin, wide: 14 + name + (pin.variable ? pill(pin.variable) : pin.wired ? 0 : field(pin)) });
    }
    if (node.sign) left.splice(1, 0, { sign: true, wide: 14 + measure(SIGNS[node.sign.text] ?? node.sign.text, "label") + 50 });
    // The run order passes through the head: it comes in at the left, and goes on at the right when there is one way on. The
    // ways that have a name stand under the head, one line each.
    const on = node.exits.length === 1 && !node.exits[0].name ? node.exits[0] : null;
    for (const pin of node.exits) if (pin !== on) right.push({ pin, exit: true, wide: measure(pin.name, "label") + 22 });
    for (const pin of node.outputs) right.push({ pin, wide: 14 + (pin.variable ? pill(pin.name) : pin.name ? measure(pin.name, "label") + 4 : 0) });
    if (node.sign) right.splice(0, 0, null);
    for (let i = 0; i < Math.max(left.length, right.length); i++) rows.push({ high: right[i]?.exit && !left[i] ? EXIT : ROW, left: left[i], right: right[i] });
    const two = Boolean(node.code || node.file);
    node.head = two ? HEAD_TWO : HEAD;
    const title = 34 + Math.max(measure(node.title, "title"), two ? measure(node.code, "code") + (node.file ? measure(node.file, "code") + (node.code ? 12 : 0) : 0) : 0);
    node.w = Math.ceil(Math.max(100, Math.min(280, title), ...rows.map((row) => (row.left?.wide ?? 0) + (row.right?.wide ?? 0) + (row.left && row.right ? 16 : 10))));
    node.pins = {};
    if (node.runs) node.pins.run = { x: 0, y: node.head / 2, side: "in", run: true };
    if (on) node.pins[on.id] = { x: node.w, y: node.head / 2, side: "out", run: true };
    let y = node.head + (rows.length > 0 ? 3 : 0);
    for (const row of rows) {
        const middle = y + row.high / 2;
        if (row.left?.pin) node.pins[row.left.pin.id] = { x: 0, y: middle, side: "in" };
        if (row.left?.sign) node.signAt = middle;
        if (row.right) node.pins[row.right.pin.id] = { x: node.w, y: middle, side: "out", run: Boolean(row.right.exit) };
        y += row.high;
    }
    node.h = Math.ceil(y + (rows.length > 0 ? FOOT : 0));
    return node;
}
/** How a sign is said beside its mark. */
export const SIGNS = { "==": "is", "!=": "is not", "<": "is less than", "<=": "is at most", ">": "is more than", ">=": "is at least", "&&": "both must be yes", "||": "one is enough" };

/**
 * Gives a place to every node of a graph (x, y), within `width` when it can. Answers the size of the whole, and how the lines
 * were broken: given back as `before`, they stay the same after a small change, so that the boxes keep their places. With a
 * `height`, the whole will be drawn smaller until it fits: a line may then be longer than `width`, when fewer lines make the
 * drawing larger.
 */
export function layout(graph, { measure, width = 800, height = Infinity, before = null }) {
    for (const node of graph.nodes) sizeNode(node, measure);
    const all = [];
    const list = (flow) => flow.forEach((step) => { all.push(step); step.branches.forEach((branch) => list(branch.flow)); });
    list(flowOf(graph));
    // For each step: 0, its values stand before it on the line; 1, they stand under what is before it; 2, a new line; 3, its
    // values have the new line, and it stands under them. For a loop, 4 more: its body stands beside it.
    const ways = all.map(({ node, loops }) => { const own = node.inputs.some((pin) => pin.wired && !pin.variable) ? [0, 1, 2, 3] : [0, 1, 2]; return loops ? [...own, ...own.map((one) => one + BESIDE)] : own; });
    const attempt = (choices, limit = width) => {
        const { place, over } = arrange(graph, new Map(all.map((step, i) => [step, choices[i]])), limit);
        return { choices, limit, place, over, cost: cost(graph, place, over, width, height, choices) };
    };
    let best = null;
    for (const [start, limit] of height === Infinity ? [[0, width], [1, width], [2, width]] : [[0, width], [1, width], [2, width], [0, width * 1.18]]) {
        let found = attempt(all.map(() => start), limit);
        for (let turn = 0, better = true; better && turn < 4; turn++) {
            better = false;
            for (let i = 0; i < Math.min(all.length, 24); i++) for (const other of ways[i]) {
                if (other === found.choices[i]) continue;
                const next = attempt(found.choices.map((one, at) => (at === i ? other : one)), limit);
                if (next.cost < found.cost - .01) { found = next; better = true; }
            }
        }
        if (!best || found.cost < best.cost - .01) best = found;
    }
    if (before?.choices.length === all.length) { const same = attempt(before.choices, before.limit); if (same.cost < best.cost * 1.3 + 60) best = same; }
    let [left, top, right, bottom] = [Infinity, Infinity, 0, 0];
    for (const [node, at] of best.place) { left = Math.min(left, at.x); top = Math.min(top, at.y); right = Math.max(right, at.x + node.w); bottom = Math.max(bottom, at.y + node.h); }
    if (graph.nodes.length === 0) return { w: 0, h: 0, broken: null };
    // The way back of a loop needs its own room: over the first line, or under the last one.
    const over = Math.max(0, ...[...best.over].map((node) => OVER - (best.place.get(node).y - top))), under = graph.wires.some((wire) => wire.kind === "loop" && !best.over.has(wire.to));
    for (const [node, at] of best.place) { node.x = Math.round(at.x - left); node.y = Math.round(at.y - top + over); node.over = best.over.has(node); }
    return { w: Math.ceil(right - left), h: Math.ceil(bottom - top + over) + (under ? 24 : 0), broken: { choices: best.choices, limit: best.limit } };
}

// The start of a function is the first word of its first line.
const flowOf = (graph) => (graph.begin ? [{ node: graph.begin, branches: [] }, ...graph.flow] : graph.flow);

function cost(graph, place, over, width, height, choices) {
    let [left, top, right, bottom, wires] = [Infinity, Infinity, -Infinity, -Infinity, 0];
    for (const [node, at] of place) { left = Math.min(left, at.x); top = Math.min(top, at.y); right = Math.max(right, at.x + node.w); bottom = Math.max(bottom, at.y + node.h); }
    for (const wire of graph.wires) {
        const a = place.get(wire.from), b = place.get(wire.to);
        if (!a || !b) continue;
        const dx = b.x - a.x - wire.from.w, dy = Math.abs(b.y + wire.to.pins[wire.into].y - a.y - wire.from.pins[wire.out].y);
        // Going back is dearer than going on: the eye reads from left to right.
        wires += (dx < 0 ? 30 - dx * .35 : dx * .22) + dy * (wire.kind === "run" ? .5 : .22);
        // A body under its loop: the way in crosses the way on.
        if (wire.kind === "run" && wire.out === "next" && wire.from.pins.body && !over.has(wire.from)) wires += 60;
    }
    // A little too wide is no harm: the whole is drawn a little smaller. Where the height counts too, what matters is how small.
    const more = Math.max(0, right - left - width), slack = width * .08, small = Math.max(0, (right - left) / width - 1, (bottom - top) / height - 1);
    return (height === Infinity ? Math.min(more, slack) * 2 + Math.max(0, more - slack) * 25 : small * 1500 + small * small * 3000) + (bottom - top) * .8 + wires + choices.reduce((sum, one) => sum + [0, 12, 24, 40][one % BESIDE], 0);
}

function arrange(graph, choice, width) {
    const placed = new Map(), over = new Set(), under = new Map(); // under: the room a node keeps below it, for the way back of its loop
    const hits = (boxes, dx, dy, own = 12) => {
        let push = 0;
        for (const [node, at] of boxes) for (const [other, there] of placed) {
            if (node === other) continue;
            const x = at.x + dx, y = at.y + dy, low = there.y + other.h + own + (under.get(other) ?? 0);
            if (x < there.x + other.w + own && x + node.w + own > there.x && y < low && y + node.h + own + (under.get(node) ?? 0) > there.y) push = Math.max(push, low + .5 - y);
        }
        return push;
    };
    const free = (boxes, dx, dy, own) => { for (let i = 0; i < 40; i++) { const push = hits(boxes, dx, dy, own); if (push === 0) break; dy += push; } return dy; };
    const put = (node, x, y) => { const at = { x, y: free(new Map([[node, { x, y: 0 }]]), 0, y) }; placed.set(node, at); return at; };
    // The values a node asks for, by how far they are: the ones that feed it, then the ones that feed those.
    const columns = (node) => {
        const out = [];
        const go = (one, depth) => { for (const pin of one.inputs) if (pin.wired && !pin.variable) { (out[depth] ??= []).push({ node: pin.wired, to: one, pin }); go(pin.wired, depth + 1); } };
        go(node, 0);
        return out;
    };
    // A flow laid by itself, at 0,0: where its nodes are, and its edges.
    const apart = (flow, limit) => {
        const kept = new Map(placed);
        placed.clear();
        lay(flow, 0, 0, limit);
        const boxes = new Map(placed);
        placed.clear();
        for (const [node, at] of kept) placed.set(node, at);
        let [left, top, right, bottom] = [0, 0, 0, 0];
        for (const [node, at] of boxes) { left = Math.min(left, at.x); top = Math.min(top, at.y); right = Math.max(right, at.x + node.w); bottom = Math.max(bottom, at.y + node.h); }
        return { boxes, left, top, right, bottom, first: flow[0]?.node };
    };
    const drop = (block, dx, dy) => { for (const [node, at] of block.boxes) placed.set(node, { x: at.x + dx, y: at.y + dy }); };

    function lay(flow, x0, y0, limit) {
        let x = x0, y = y0, low = y0;
        flow.forEach((step, i) => {
            const { node } = step, option = choice.get(step) % BESIDE, beside = choice.get(step) >= BESIDE, values = columns(node);
            const wide = values.reduce((sum, list) => sum + Math.max(...list.map((one) => one.node.w)) + GAP, 0);
            // The triangles of a line stand at one height: a taller head goes up, and the wire between them stays straight.
            const rise = node.pins.run?.y ?? node.pins[node.exits[0]?.id]?.y ?? 0;
            if (option >= 2 && i > 0) { x = x0; y = low + LINE + HEAD_TWO / 2; }
            const above = option === 3 && values.length > 0;
            let at = above ? { x: x + wide, y: y - rise } : put(node, option === 1 ? x : x + wide, y - rise);
            if (above) placed.set(node, at); else low = Math.max(low, at.y + node.h);
            let edge = at.x - GAP;
            for (const list of values) {
                let next = at.y + (above ? 0 : DROP), narrow = edge;
                for (const one of list) {
                    const spot = placed.get(one.to), wish = spot.y + one.to.pins[one.pin.id].y - one.node.pins.out.y;
                    const there = put(one.node, edge - one.node.w, Math.max(next, wish));
                    next = there.y + one.node.h + STACK;
                    narrow = Math.min(narrow, there.x);
                    low = Math.max(low, there.y + one.node.h);
                }
                edge = narrow - GAP;
            }
            if (above) {
                placed.delete(node);
                at = put(node, Math.max(x0, Math.min(at.x - GAP + 20, x0 + limit - node.w)), low + LINE);
                low = Math.max(low, at.y + node.h);
                y = at.y + rise;
            }
            const right = at.x + node.w;
            x = right + GAP;
            const bodies = step.branches.filter((branch) => branch.flow.length > 0);
            if (bodies.length === 0) return;
            const last = i === flow.length - 1;
            if (step.loops) {
                const body = apart(bodies[0].flow, limit), wide = body.right - body.left;
                if (beside && right + GAP + 6 + wide <= x0 + limit * 1.1) {
                    const bx = right + GAP + 6, by = free(body.boxes, bx - body.left, at.y + node.pins.body.y - body.first.pins.run.y);
                    drop(body, bx - body.left, by);
                    over.add(node);
                    low = Math.max(low, by + body.bottom);
                    x = bx;
                    y = by + body.bottom + STACK + 6 + HEAD_TWO / 2;
                    return;
                }
                let bx = right + GAP, by = at.y + node.h + 34;
                if (bx + wide > x0 + limit) bx = Math.max(x0 + 26, x0 + limit - wide);
                else if (last) by = at.y + node.pins.body.y - body.first.pins.run.y;
                // A body that goes further left than its loop leaves an empty line above it, for the way in and the way back.
                by = free(body.boxes, bx - body.left, by, bx < at.x - 8 ? 36 : 12);
                drop(body, bx - body.left, by);
                for (const inside of body.boxes.keys()) under.set(inside, (under.get(inside) ?? 0) + 14);
                low = Math.max(low, by + body.bottom + 24);
                return;
            }
            const blocks = bodies.map((branch) => ({ ...apart(branch.flow, limit - 40), exit: branch.exit }));
            const wideOnes = Math.max(...blocks.map((one) => one.right - one.left)), high = blocks.reduce((sum, one) => sum + one.bottom - one.top + STACK, -STACK);
            const aside = right + GAP + 6 + wideOnes <= x0 + limit;
            const bx = aside ? right + GAP + 6 : Math.max(x0 + 34, x0 + limit - wideOnes);
            // Two ways out or more open like a fan, around the node they leave.
            let by = !aside ? at.y + node.h + 30 : blocks.length > 1 && last ? at.y + (node.h - high) / 2 : at.y + node.pins[blocks[0].exit].y - blocks[0].first.pins.run.y;
            if (blocks.length > 1 && aside && !last) by = at.y + node.pins[blocks[0].exit].y - blocks[0].first.pins.run.y;
            for (const block of blocks) {
                by = free(block.boxes, bx - block.left, by - block.top);
                drop(block, bx - block.left, by);
                low = Math.max(low, by + block.bottom);
                by += block.bottom + STACK;
            }
            if (aside) x = bx + wideOnes + GAP; else x = right + GAP;
        });
        return low;
    }
    lay(flowOf(graph), 0, 0, width);
    return { place: placed, over };
}
