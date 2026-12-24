// The way a program really takes through its graph. The same program is written again with a word before each statement that
// says it runs (marked); Froglet compiles and runs it, and what it prints tells its steps (stepsOf); then the steps become a
// walk on the drawing (walk): which wire, which node, which line printed.
import { apply } from "./edits.js";
import { graphOf } from "./graph.js";

export const MARK = "\u2063"; // a sign nobody types: it tells the steps from what the program prints

/** The functions a node asks for, by its values and by itself, in the order they are called. */
function asked(node) {
    const out = [];
    for (const pin of node.inputs) if (pin.wired && !pin.variable) out.push(...asked(pin.wired));
    if (node.calls) out.push(node);
    return out;
}

/** The program with its marks, and what each mark stands for: { kind, file, fun, at, calls, name }. */
export function marked(project) {
    const files = {}, places = [];
    for (const [file, tree] of Object.entries(project.files)) {
        const ops = [], write = (at, text) => ops.push({ start: at, end: at, text });
        for (const fun of [null, ...tree.items.filter((item) => item.kind === "fun").map((item) => item.own.name)]) for (const node of graphOf(project, file, fun).nodes) {
            const { statement } = node, own = node.outputs.find((pin) => pin.variable);
            const mark = (kind, name = "") => `print("${MARK}${places.push({ kind, file, fun, at: node.at, name, calls: kind === "statement" ? asked(node).map((one) => one.calls.name) : [], ends: node.role === "return" }) - 1}"${name ? `, ${name}` : ""}); `;
            if (node.role === "start") write(node.item.body.start + 1, ` ${mark("start")}${node.outputs.map((pin) => mark("worth", pin.name)).join("")}`);
            if (!statement || node.letter !== "s" || node.block.kind === "arm" || statement.chained) continue;
            write(statement.start, mark("statement"));
            if (own && (statement.kind === "set" || statement.kind === "assign")) write(statement.stop, `; ${mark("worth", own.name)}`);
            if (own && statement.kind === "for") write(statement.body.start + 1, ` ${mark("worth", own.name)}`);
        }
        files[file] = apply(project.texts[file], ops).text;
    }
    return { files, places };
}

/** What a marked program printed, as steps: a place of `marked`, with what a variable is worth, or { print: line }. */
export const stepsOf = (lines, places) => lines.map((line) => {
    if (!line.startsWith(MARK)) return { kind: "print", print: line };
    const [, number, worth] = /^.(\d+)(?: ([^]*))?$/u.exec(line) ?? [];
    return { ...places[number], worth };
}).filter((step) => step.kind);

/** The wires of the run order from one node to another, by the shortest way. */
function between(graph, from, to) {
    const seen = new Map(), next = [from];
    while (next.length > 0) {
        const node = next.shift();
        for (const wire of graph.wires) {
            if (wire.from !== node || wire.kind === "value" || seen.has(wire.to)) continue;
            seen.set(wire.to, wire);
            if (wire.to !== to) { next.push(wire.to); continue; }
            const way = [wire];
            while (way[0].from !== from) way.unshift(seen.get(way[0].from));
            return way;
        }
    }
    return [];
}

/**
 * The steps, on the graphs that are drawn. Answers the moves of whoever swims them,
 *   { kind: "go", node, by }     to a node, by these wires; without a wire, it begins there
 *   { kind: "call", node, to }   from a call to the function it calls, when that one is drawn
 *   { kind: "back", node }       that function is over: at the call again
 *   { kind: "asks", node }       a call whose function is not drawn
 *   { kind: "print", line, node } and { kind: "worth", node, pin, text }
 * and what was seen on the way, by name: { nodes, wires }.
 */
export function walk(steps, graphs) {
    const moves = [], nodes = new Set(), wires = new Set(), stack = [], top = () => stack.at(-1);
    const see = (node) => { nodes.add(node.id); for (const pin of node.inputs) if (pin.wired && !pin.variable) see(pin.wired); };
    const drawn = (step) => graphs.find((graph) => graph.file === step.file && graph.name === step.fun) ?? null;
    const nodeOf = (graph, at) => graph?.nodes.find((node) => node.at === at && node.letter !== "v") ?? null;
    function leave() {
        const { graph, last, call } = stack.pop();
        // The end of a loop's body goes back to its loop, even when nothing comes after.
        const loop = graph?.wires.find((wire) => wire.kind === "loop" && wire.from === last);
        if (loop) wires.add(loop.id);
        if (call) moves.push({ kind: "back", node: call });
    }
    for (const step of steps) {
        const graph = drawn(step), node = nodeOf(graph, step.at);
        if (step.kind === "print") {
            // What a function gives back is printed by the one that called it.
            while (stack.length > 1 && top().ends && top().calls.length === 0) leave();
            moves.push({ kind: "print", line: step.print, node: stack.findLast((one) => one.graph)?.last ?? null });
        } else if (step.kind === "start") {
            while (stack.length > 1 && !top().calls.includes(step.fun)) leave();
            const from = top(), i = from?.calls.indexOf(step.fun) ?? -1;
            if (i >= 0) from.calls.splice(i, 1);
            const call = from?.last ? asked(from.last).filter((one) => one.calls.name === step.fun)[from.used.filter((name) => name === step.fun).length] ?? null : null;
            from?.used.push(step.fun);
            if (node) { moves.push(call ? { kind: "call", node: call, to: node } : { kind: "go", node, by: [] }); see(node); } else if (call) moves.push({ kind: "asks", node: call });
            stack.push({ file: step.file, fun: step.fun, graph, last: node, call: node ? call : null, calls: [], used: [], ends: false });
        } else {
            while (stack.length > 1 && (top().file !== step.file || top().fun !== step.fun || (top().ends && step.kind === "statement"))) leave();
            if (step.kind === "worth") {
                const pin = node?.outputs.find((one) => one.variable === step.name);
                if (pin) moves.push({ kind: "worth", node, pin: pin.id, text: step.worth });
                continue;
            }
            if (!top()) stack.push({ file: step.file, fun: step.fun, graph, last: null, call: null });
            const own = top();
            if (node) {
                const by = own.last ? between(graph, own.last, node) : [];
                for (const wire of by) { wires.add(wire.id); nodes.add(wire.to.id); }
                moves.push({ kind: "go", node, by });
                see(node);
            }
            Object.assign(own, { last: node, calls: [...step.calls], used: [], ends: step.ends });
        }
    }
    while (stack.length > 0) leave();
    return { moves, path: { nodes, wires } };
}
