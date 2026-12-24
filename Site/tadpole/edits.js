// What a gesture writes: the smallest change of the text, and nothing around it. An edit is { file, ops }, where each op
// says which letters go and what comes in their place: { start, end, text }. A statement that moves keeps the trace of the
// place it had ({ from }), so that its node moves too instead of being drawn again.
import { commentAbove, cut, endOfLine, startOfLine } from "./parse.js";

/** Writes ops in a text: the new text, the places that changed in it, and where a letter of the old text stands now. */
export function apply(text, ops) {
    const list = [...ops].sort((a, b) => a.start - b.start || a.end - b.end), ranges = [];
    let out = "", at = 0;
    for (const op of list) {
        out += text.slice(at, op.start);
        op.at = out.length;
        out += op.text;
        if (op.text) ranges.push({ start: op.at + (op.quiet ?? 0), end: out.length });
        at = op.end;
    }
    out += text.slice(at);
    const moved = (place) => {
        let shift = 0;
        for (const op of list) {
            if (op.start === op.end ? op.start <= place : op.end <= place) { shift += op.text.length - (op.end - op.start); continue; }
            if (op.start === place) return op.text ? op.at : (follow(place) ?? null);
            if (op.start < place) return follow(place) ?? null;
            break;
        }
        return place + shift;
    };
    const follow = (place) => {
        for (const op of list) if (op.from && op.from.start <= place && place < op.from.end) {
            const lines = text.slice(op.from.start, place).split("\n").length - 1; // each line after the first changed its margin
            return op.at + (op.quiet ?? 0) + (place - op.from.start) + op.from.shift * lines;
        }
        return null;
    };
    return { text: out, ranges, moved };
}

/** What is different between two texts, as one op: what they share at both ends stays. */
export function between(before, after) {
    if (before === after) return [];
    let start = 0, tail = 0;
    const most = Math.min(before.length, after.length);
    while (start < most && before[start] === after[start]) start++;
    while (tail < most - start && before.at(-1 - tail) === after.at(-1 - tail)) tail++;
    return [{ start, end: before.length - tail, text: after.slice(start, after.length - tail) }];
}

// ---- values
/** What stands in a pin. A value made of several parts gets its own brackets where the node needs them. */
export function write(file, node, pin, text) {
    const said = text.trim();
    if (!said) return null;
    const parts = node.sign || node.icon === "not" ? cut(said).filter((word) => word.kind === "sign" && /^(\|\||&&|==|!=|<=?|>=?|\?\?)$/.test(word.text)) : [];
    const weak = parts.length > 0 && !/^\(.*\)$/.test(said) && !(node.sign?.both && parts.every((word) => word.text !== "||" && word.text !== "??" && (word.text !== "&&" || node.sign.text === "&&")));
    const written = weak ? `(${said})` : said;
    return written === pin.text ? null : { file, ops: [{ start: pin.start, end: pin.end, text: written }] };
}
export const sign = (file, node, text) => (node.sign.text === text ? null : { file, ops: [{ start: node.sign.start, end: node.sign.end, text }] });

// ---- statements
const indentAt = (text, at) => /^[ \t]*/.exec(text.slice(startOfLine(text, at)))[0];
/** How this file goes in: the smallest margin it has, or four spaces. */
export function unitOf(text) {
    const margins = text.split("\n").map((line) => /^( +|\t+)\S/.exec(line)?.[1]).filter(Boolean).sort((a, b) => a.length - b.length);
    return margins[0] ?? "    ";
}
const inner = (text, block) => (block.statements.length > 0 && text.slice(block.start, block.statements[0].start).includes("\n") ? indentAt(text, block.statements[0].start) : indentAt(text, block.start) + unitOf(text));

/** Where a statement would come after a way out of a node: { after: statement } or { first: block }, or { other: if }. At the end of a file, { last: its length }. */
export function spotOf(graph, node, exit) {
    if (node.role === "start") return { first: node.item.body };
    const { statement } = node;
    if (exit === "yes") return { first: statement.then };
    if (exit === "no") return statement.other?.kind === "block" ? { first: statement.other } : statement.other ? { after: statement } : { other: statement };
    if (exit === "body") return { first: statement.body };
    if (exit?.startsWith("case")) {
        const { body } = statement.arms[+exit.slice(4)];
        return body.kind === "block" ? { first: body } : { after: statement };
    }
    return statement ? { after: statement } : null;
}
/** Just before a statement: where a wire pulled from the pin that the run comes in by would write. */
export const spotBefore = (node) => (node.statement && !node.statement.chained ? { before: node.statement } : null);
/** The op that writes lines at such a place. */
function putting(text, spot, lines) {
    const join = (margin) => lines.map((line) => (line ? margin + line : line)).join("\n");
    if (spot.after) {
        const at = spot.after.stop, margin = indentAt(text, spot.after.start), rest = text.slice(at, endOfLine(text, at));
        // What follows on the line, a comment, stays with its statement.
        const end = /^\s*\/\//.test(rest) ? endOfLine(text, at) : at;
        return { start: end, end, text: `\n${join(margin)}`, quiet: 1 + margin.length, margin };
    }
    if (spot.before) {
        const margin = indentAt(text, spot.before.start), at = commentAbove(text, spot.before.start)?.start ?? startOfLine(text, spot.before.start);
        return { start: at, end: at, text: `${join(margin)}\n`, quiet: margin.length, margin };
    }
    if (spot.first) {
        const block = spot.first, margin = inner(text, block);
        if (block.statements.length === 0) return { start: block.start + 1, end: block.end - 1, text: `\n${join(margin)}\n${indentAt(text, block.start)}`, quiet: 1 + margin.length, margin };
        const at = block.start + 1;
        return { start: at, end: at, text: `\n${join(margin)}`, quiet: 1 + margin.length, margin };
    }
    if (spot.last !== undefined) {
        // The end of a file where nothing runs yet.
        const before = text.trimEnd().length, gap = before > 0 ? "\n\n" : "";
        return { start: before, end: text.length, text: `${gap}${join("")}\n`, quiet: gap.length, margin: "" };
    }
    const outer = indentAt(text, spot.other.start), margin = outer + unitOf(text);
    return { start: spot.other.then.end, end: spot.other.then.end, text: ` else {\n${join(margin)}\n${outer}}`, quiet: 8 + margin.length, margin };
}
/** Adds a statement. In `code`, a tab stands for one step of the margin. */
export function insert(file, text, spot, code) {
    const unit = unitOf(text);
    return { file, ops: [putting(text, spot, code.split("\n").map((line) => line.replace(/\t/g, unit)))] };
}

/** The lines of a statement, with the comments that stand above it. */
function linesOf(text, statement) {
    const alone = !text.slice(startOfLine(text, statement.start), statement.start).trim() && /^\s*(\/\/.*)?$/.test(text.slice(statement.stop, endOfLine(text, statement.stop)));
    if (!alone) return { start: statement.start, end: statement.stop, alone };
    const above = commentAbove(text, statement.start);
    return { start: above?.start ?? startOfLine(text, statement.start), end: Math.min(text.length, endOfLine(text, statement.stop) + 1), alone };
}
export function remove(file, text, node) {
    if (!node.statement || node.letter !== "s" || node.statement.chained) return null;
    const { start, end } = linesOf(text, node.statement);
    return { file, ops: [{ start, end, text: "" }] };
}
/** A statement goes to another place of the run order: its lines move, and take the margin of their new place. */
export function move(file, text, node, spot) {
    if (!node.statement || node.letter !== "s" || node.statement.chained || !spot) return null;
    const lines = linesOf(text, node.statement);
    const goal = putting(text, spot, [""]);
    if (goal.start > lines.start && goal.start < lines.end - (lines.alone ? 1 : 0)) return null; // inside itself
    const moved = text.slice(lines.start, lines.alone ? lines.end - (text[lines.end - 1] === "\n" ? 1 : 0) : lines.end), margin = lines.alone ? indentAt(text, node.statement.start) : "";
    const op = putting(text, spot, moved.split("\n").map((line) => (line.startsWith(margin) ? line.slice(margin.length) : line.trimStart())));
    op.from = { start: lines.start + margin.length, end: lines.end, shift: op.margin.length - margin.length };
    op.quiet = 1 + op.margin.length;
    const edit = { file, ops: [{ start: lines.start, end: lines.end, text: "" }, op] };
    return apply(text, edit.ops).text === text ? null : edit;
}

// ---- names
/** The new name of a function, where it is made and everywhere this file calls it. */
export function rename(file, text, old, name) {
    if (!/^[\p{L}_][\p{L}\p{N}_]*$/u.test(name) || name === old) return null;
    const words = cut(text).filter((word) => word.kind !== "comment");
    if (words.some((word, i) => word.kind === "name" && word.text === name && (words[i - 1]?.text === "fun" || words[i + 1]?.text === "("))) return { taken: name };
    return { file, ops: words.filter((word, i) => word.kind === "name" && word.text === old && (words[i + 1]?.text === "(" || words[i - 1]?.text === "fun")).map((word) => ({ start: word.start, end: word.end, text: name })) };
}

// ---- what one can add
/** The variables that can be used at a place, the nearest first: { name, type }. */
export function seenAt(graph, spot) {
    const at = spot.last ?? (spot.after ? spot.after.stop : spot.before ? spot.before.start : spot.first ? spot.first.start + 1 : spot.other.then.end), seen = new Map();
    const blocks = [];
    const go = (block) => { blocks.push(block); for (const one of block.statements ?? []) for (const child of [one.then, one.other, one.body, ...(one.arms ?? []).map((arm) => arm.body)]) if (child?.kind === "block" && child.start < at && at <= child.end) go(child); };
    go(graph.root);
    for (const node of graph.nodes) for (const pin of node.outputs) {
        if (!pin.variable) continue;
        const own = node.role === "start" || (node.icon === "loop" ? blocks.includes(node.statement.body) : blocks.includes(node.block) && node.end <= at);
        if (own) { seen.delete(pin.name); seen.set(pin.name, pin.type); }
    }
    return [...seen].map(([name, type]) => ({ name, type })).reverse();
}
/** A value to begin with, for a type: a variable that is there, or a small one. */
export function sample(project, type, seen) {
    const found = type && seen.find((one) => one.type === type);
    if (found) return found.name;
    const known = project.enums.get(type);
    if (known) return `${type}.${known.item.values[0].name}`;
    const record = project.records.get(type);
    if (record) return `${type}(${record.item.fields.map((field) => `${field.name}: ${sample(project, field.type, [])}`).join(", ")})`;
    return { Int: "3", Float: "1.5", String: '"Lily"', Bool: "true", Any: '"Lily"' }[type] ?? (/^List/.test(type) ? "[]" : '"Lily"');
}
const free = (name, seen) => { let one = name, i = 2; while (seen.some((other) => other.name === one)) one = name + i++; return one; };
/** The functions a file can call by their bare name: its own, and those it imports. */
export function callable(project, file) {
    const named = new Set(project.files[file].items.flatMap((item) => (item.kind === "import" ? item.names.map((one) => one.name) : [])));
    return [...project.functions.values()].filter((one) => one.file === file || named.has(one.name));
}
/**
 * What the toolbox offers at a place, as statements to write: { group, title, code, text }. A wire let go in the empty says
 * what it carries: `variable` and `type`; only what can take it is offered then.
 */
export function toolbox(project, file, graph, spot, carried = null) {
    const seen = seenAt(graph, spot), out = [], type = carried?.type ?? "", own = carried?.variable ?? "";
    const add = (group, title, code, text) => out.push({ group, title, code, text });
    const number = seen.find((one) => one.type === "Int")?.name, truth = seen.find((one) => one.type === "Bool")?.name;
    const print = (word) => `print(${word})`;
    for (const one of callable(project, file)) {
        if (one.name === graph.name && one.file === graph.file) continue; // a function that calls itself without end
        const at = own ? one.item.inputs.findIndex((input) => input.type === type) : -1;
        if (own && at < 0) continue;
        const others = seen.filter((other) => other.name !== own);
        const values = one.item.inputs.map((input, i) => (i === at ? own : input.given ? null : sample(project, input.type, others))).filter(Boolean);
        add("file", one.title || one.name, one.title ? one.name : "", `${one.name}(${values.join(", ")})`);
    }
    if (own) {
        add("library", "print", "", print(own));
        const cases = project.enums.get(type)?.item.values;
        if (cases) add("flow", "Match", `match (${own})`, `match (${own}) {\n${cases.map((one) => `\t${type}.${one.name} => {\n\t\tprint("${one.name}")\n\t}`).join("\n")}\n}`);
        if (type === "Bool") add("flow", "Branch", `if (${own})`, `if (${own}) {\n\tprint("Yes")\n}`);
        if (type === "Int") add("flow", "Branch", `if (${own} > 1)`, `if (${own} > 1) {\n\tprint("More than one")\n}`);
        if (type === "Int") add("flow", "For each", `for (turn in 0..${own})`, `for (${free("turn", seen)} in 0..${own}) {\n\tprint(${free("turn", seen)})\n}`);
        if (type === "String") add("flow", "Branch", `if (${own} == "Lily")`, `if (${own} == "Lily") {\n\tprint("Hello, Lily")\n}`);
        const name = free("other", seen);
        add("variable", `Set ${name}`, `var ${name}`, `var ${name} = ${own}`);
        return out;
    }
    add("library", "print", "", print(number ?? '"Hello"'));
    add("flow", "Branch", "if", `if (${truth ?? (number ? `${number} > 1` : "true")}) {\n\tprint("Yes")\n}`);
    add("flow", "While", "while", `while (false) {\n\tprint("Again")\n}`);
    add("flow", "For each", "for", `for (${free("turn", seen)} in 0..3) {\n\tprint(${free("turn", seen)})\n}`);
    for (const one of seen) if (project.enums.has(one.type)) add("flow", "Match", `match (${one.name})`, `match (${one.name}) {\n${project.enums.get(one.type).item.values.map((value) => `\t${one.type}.${value.name} => {\n\t\tprint("${value.name}")\n\t}`).join("\n")}\n}`);
    const name = free("flies", seen);
    add("variable", `Set ${name}`, `var ${name}`, `var ${name} = 3`);
    if (graph.owner) add("flow", "Return", "return", graph.owner.gives ? `return ${sample(project, graph.owner.gives, seen)}` : "return");
    return out;
}

/** Whether a value of a type can go in a pin, as far as this page knows. The compiler has the last word. */
export const fits = (from, to) => !from || !to || from === to || to === "Any" || (from === "Int" && to === "Float");
