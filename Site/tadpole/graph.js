// From the tree of a file to what the page draws: nodes, their pins, and the wires between them. The rules are Tadpole's.
// The run order and the values are two kinds of wire. A statement has a node; so has a call, a comparison or a condition
// inside a value; arithmetic, a field and a plain value stay as text in the pin they fill.
import { commentAbove, cut, parse, said } from "./parse.js";

const DECLARED = new Set(["import", "enum", "record", "fun"]);
const COMPARE = new Set(["==", "!=", "<", "<=", ">", ">="]), BOTH = new Set(["&&", "||"]);

/** The colour of a type: its pins, its wires and the names of its variables have it, so one sees what goes with what. */
export function inkOf(type) {
    const bare = (type ?? "").replace(/\?$/, "");
    if (/^(List|Map|Set|Range)\b/.test(bare)) return "#7B6BB0";
    return { Int: "#DD7A1E", Float: "#DD7A1E", String: "#C4507E", Bool: "#A98A1C", "": "#8A9A8F", Any: "#8A9A8F" }[bare] ?? "#2F7FB5";
}

/** The files of a program, read: `files` gives each text by its name. */
export function readProject(files) {
    const project = { texts: files, files: {}, functions: new Map(), records: new Map(), enums: new Map() };
    for (const [file, text] of Object.entries(files)) {
        const tree = parse(text);
        project.files[file] = tree;
        for (const item of tree.items) {
            const place = { fun: project.functions, record: project.records, enum: project.enums }[item.kind];
            if (place && !place.has(item.own.name)) place.set(item.own.name, { name: item.own.name, file, item, title: said(commentAbove(text, item.start)).find((line) => !line.startsWith("@")) ?? "" });
        }
    }
    return project;
}

/** What a file does by itself: its statements, outside of any function. */
export const script = (project, file) => project.files[file].items.filter((item) => !DECLARED.has(item.kind));

/** The graph of a function, or of what a file does by itself when `name` is null: { nodes, wires, flow }. */
export function graphOf(project, file, name = null) {
    const { text, items } = project.files[file];
    const owner = name === null ? null : items.find((item) => item.kind === "fun" && item.own.name === name);
    if (name !== null && !owner) return null;
    const nodes = [], wires = [], known = [];

    // ---- the variables: each one belongs to a block, and is seen from there and from the blocks inside
    const define = (variable, type, block, start, node, pin) => known.push({ name: variable, type, block, start, node, pin });
    const find = (variable, at, blocks) => {
        let best = null;
        for (const one of known) if (one.name === variable && one.start < at && blocks.includes(one.block) && (!best || one.start >= best.start)) best = one;
        return best;
    };
    const typeOf = (value, blocks) => {
        const of = (one) => typeOf(one, blocks);
        switch (value?.kind) {
            case "number": return /[.eE]/.test(text.slice(value.start, value.end)) ? "Float" : "Int";
            case "string": return "String";
            case "bool": return "Bool";
            case "paren": return of(value.value);
            case "unary": return value.sign === "!" ? "Bool" : of(value.value);
            case "list": return value.items.length ? `List<${of(value.items[0])}>` : "List";
            case "name": return find(value.name, value.start, blocks)?.type ?? "";
            case "binary": {
                if (COMPARE.has(value.sign) || BOTH.has(value.sign)) return "Bool";
                if (value.sign.startsWith("..")) return "Range";
                const both = [of(value.left), of(value.right)];
                return both.includes("String") ? "String" : both.includes("Float") ? "Float" : both[0] || both[1];
            }
            case "member": {
                if (value.of.kind === "name" && project.enums.has(value.of.name)) return value.of.name;
                const record = project.records.get(of(value.of));
                return record?.item.fields.find((field) => field.name === value.name)?.type ?? (value.name === "length" ? "Int" : "");
            }
            case "call": return project.functions.get(value.name)?.item.gives ?? (project.records.has(value.name) ? value.name : value.name === "str" ? "String" : "");
            default: return "";
        }
    };

    // ---- the nodes
    const add = (letter, at, made) => {
        const node = { letter, at, inputs: [], outputs: [], exits: [], runs: true, sign: null, title: "", code: "", file: "", calls: null, ...made };
        nodes.push(node);
        return node;
    };
    const wire = (kind, from, out, to, into, colour) => wires.push({ kind, from, out, to, into, colour });
    /** The value that reaches a pin: a wire from a variable, a node of its own, or text in the pin. */
    function input(node, pinName, type, value, blocks, more = {}) {
        const bare = value.kind === "paren" ? value.value : value;
        const pin = { id: "in" + node.inputs.length, name: pinName, type: type || typeOf(value, blocks), start: value.start, end: value.end, text: text.slice(value.start, value.end), wired: null, variable: "", inks: [], blocks, value: bare, ...more };
        node.inputs.push(pin);
        const seen = bare.kind === "name" ? find(bare.name, bare.start, blocks) : null;
        if (seen) {
            Object.assign(pin, { variable: seen.name, ink: inkOf(seen.type), wired: seen.node });
            wire("value", seen.node, seen.pin, node, pin.id, pin.ink);
            return pin;
        }
        const made = valueNode(bare, blocks);
        if (made) {
            pin.wired = made;
            wire("value", made, "out", node, pin.id, inkOf(made.outputs[0].type));
        } else {
            // The variables that stand in a text keep their colour.
            for (const word of cut(pin.text)) {
                const one = word.kind === "name" && find(word.text, value.start + word.start, blocks);
                if (one) pin.inks.push({ start: word.start, end: word.end, colour: inkOf(one.type) });
            }
            if (project.enums.has(pin.type)) pin.choices = project.enums.get(pin.type).item.values.map((one) => `${pin.type}.${one.name}`);
        }
        return pin;
    }
    function given(node, call, blocks) {
        const known = project.functions.get(call.name) ?? project.records.get(call.name), fields = known?.item.inputs ?? known?.item.fields ?? [];
        call.inputs.forEach((one, i) => {
            const field = one.label ? fields.find((field) => field.name === one.label) : fields[i];
            input(node, field?.name ?? one.label ?? "", field?.type ?? "", one.value, blocks, { label: one.label, argument: i });
        });
    }
    function called(call) {
        const known = project.functions.get(call.name), record = project.records.get(call.name);
        const one = known ?? record;
        return {
            title: one?.title || `${record ? "new " : ""}${call.name}`, code: one?.title ? `${record ? "new " : ""}${call.name}` : "",
            file: one && one.file !== file ? one.file : "", calls: known ? { file: known.file, name: known.name } : null, known: Boolean(one), call,
        };
    }
    const isCall = (value) => value.kind === "call" && value.of.kind === "name";
    function valueNode(value, blocks) {
        const node = (made) => add("v", made.mark, { runs: false, start: value.start, end: value.end, outputs: [{ id: "out", name: "", type: typeOf(value, blocks) }], ...made });
        if (isCall(value)) {
            const one = called(value), made = node({ mark: value.open, role: one.known ? "value" : "library", ...one });
            given(made, value, blocks);
            return made;
        }
        if (value.kind === "binary" && (COMPARE.has(value.sign) || BOTH.has(value.sign))) {
            const both = BOTH.has(value.sign);
            const made = node({ mark: value.signStart, role: "value", icon: both ? "both" : "compare", title: both ? "Both / either" : "Compare", sign: { text: value.sign, start: value.signStart, end: value.signEnd, both } });
            const left = typeOf(value.left, blocks), right = typeOf(value.right, blocks);
            input(made, "", both ? "Bool" : left || right, value.left, blocks);
            input(made, "", both ? "Bool" : right || left, value.right, blocks);
            return made;
        }
        if (value.kind === "unary" && value.sign === "!") {
            const made = node({ mark: value.start, role: "value", icon: "not", title: "Not" });
            input(made, "", "Bool", value.value, blocks);
            return made;
        }
        return null;
    }
    const next = { id: "next", name: "" };

    // ---- the statements, in the order they run
    function steps(statements, blocks) {
        return statements.map((statement) => step(statement, blocks));
    }
    function step(statement, blocks) {
        const block = blocks.at(-1), { start, end } = statement;
        const node = (made) => add("s", start, { statement, block, start, end, comment: said(commentAbove(text, start)).join(" "), exits: [next], ...made });
        const flow = (body) => ({ body, flow: steps(body.statements, [...blocks, body]) });
        switch (statement.kind) {
            case "do": {
                if (isCall(statement.value)) {
                    const one = called(statement.value), gives = project.functions.get(statement.value.name)?.item.gives;
                    const made = node({ role: one.known ? "call" : "library", outputs: gives ? [{ id: "out", name: "result", type: gives }] : [], ...one });
                    given(made, statement.value, blocks);
                    return { node: made, branches: [] };
                }
                const made = node({ role: "raw", title: "Evaluate" });
                input(made, "", "", { ...statement.value, kind: "raw" }, blocks);
                return { node: made, branches: [] };
            }
            case "set": case "assign": {
                const { own, value } = statement, plain = /^[\p{L}\p{N}_]+$/u.test(own.name), before = plain && find(own.name, start, blocks);
                const type = statement.type || (statement.kind === "assign" && before ? before.type : "") || typeOf(value, blocks);
                const made = node({ role: "variable", title: `${statement.word === "const" ? "Const" : "Set"} ${own.name}` });
                if (value) input(made, statement.sign && statement.sign !== "=" ? statement.sign : "", type, value, blocks);
                if (plain) {
                    made.outputs = [{ id: "out", name: own.name, type, variable: own.name, ink: inkOf(type) }];
                    define(own.name, type, block, end, made, "out");
                }
                return { node: made, branches: [] };
            }
            case "if": {
                const made = node({ role: "flow", icon: "branch", title: "Branch", exits: [{ id: "yes", name: "yes" }, { id: "no", name: "no" }] });
                input(made, "condition", "Bool", statement.condition, blocks);
                const branches = [{ exit: "yes", ...flow(statement.then) }];
                if (statement.other?.kind === "if") branches.push({ exit: "no", body: null, flow: [step(statement.other, blocks)] });
                else if (statement.other) branches.push({ exit: "no", ...flow(statement.other) });
                return { node: made, branches };
            }
            case "while": {
                const made = node({ role: "flow", icon: "loop", title: "While", exits: [{ id: "body", name: "loop body" }, { id: "next", name: "completed" }] });
                input(made, "condition", "Bool", statement.condition, blocks);
                return { node: made, loops: true, branches: [{ exit: "body", ...flow(statement.body) }] };
            }
            case "for": {
                const { own, items } = statement, listed = typeOf(items, blocks), type = listed === "Range" ? "Int" : /^List<(.*)>$/.exec(listed)?.[1] ?? "";
                const made = node({ role: "flow", icon: "loop", title: `For each ${own.name}`, exits: [{ id: "body", name: "loop body" }, { id: "next", name: "completed" }] });
                input(made, "items", listed, items, blocks);
                made.outputs = [{ id: "out", name: own.name, type, variable: own.name, ink: inkOf(type) }];
                define(own.name, type, statement.body, start, made, "out");
                return { node: made, loops: true, branches: [{ exit: "body", ...flow(statement.body) }] };
            }
            case "match": {
                const made = node({ role: "flow", icon: "branch", title: "Match", exits: statement.arms.map((arm, i) => ({ id: "case" + i, name: arm.pattern.text, arm })) });
                input(made, "subject", "", statement.subject, blocks);
                const branches = statement.arms.map((arm, i) => {
                    const body = arm.body.kind === "block" ? arm.body : { kind: "arm", statements: [{ kind: "do", value: arm.body, start: arm.body.start, end: arm.body.end, stop: arm.body.end }], start: arm.body.start, end: arm.body.end };
                    return { exit: "case" + i, ...flow(body) };
                });
                return { node: made, branches };
            }
            case "return": {
                const made = node({ role: "return", title: "Return", exits: [] });
                if (statement.value) input(made, "", owner?.gives ?? "", statement.value, blocks);
                return { node: made, ends: true, branches: [] };
            }
            case "break": case "continue": return { node: node({ role: "flow", icon: "loop", title: statement.kind === "break" ? "Break" : "Continue", exits: [] }), ends: true, branches: [] };
            default: {
                const made = node({ role: "raw", title: "Code" });
                input(made, "", "", { ...statement, kind: "raw" }, blocks);
                return { node: made, branches: [] };
            }
        }
    }
    // The run order: every way out that is open goes to the next statement, and the end of a loop's body goes back to it.
    function run(flow, open) {
        for (const step of flow) {
            for (const [from, exit] of open) wire("run", from, exit, step.node, "run", "");
            if (step.ends) { open = []; continue; }
            if (step.loops) {
                for (const [from, exit] of run(step.branches[0].flow, [[step.node, "body"]])) if (from !== step.node) wire("loop", from, exit, step.node, "run", "");
                open = [[step.node, "next"]];
            } else if (step.branches.length > 0) {
                const ends = step.branches.flatMap((branch) => run(branch.flow, [[step.node, branch.exit]]));
                open = [...ends, ...step.node.exits.filter((exit) => !step.branches.some((branch) => branch.exit === exit.id)).map((exit) => [step.node, exit.id])];
            } else open = [[step.node, "next"]];
        }
        return open;
    }

    let begin = null, statements;
    if (owner) {
        const own = project.functions.get(name)?.item === owner ? project.functions.get(name) : { title: "" };
        begin = add("f", owner.own.start, { role: "start", runs: false, title: own.title || name, code: own.title ? name : "", exits: [next], item: owner, start: owner.start, end: owner.end, rename: { start: owner.own.start, end: owner.own.end, name } });
        begin.outputs = owner.inputs.map((one) => ({ id: "out:" + one.name, name: one.name, type: one.type, variable: one.name, ink: inkOf(one.type) }));
        for (const one of owner.inputs) define(one.name, one.type, owner.body, one.start, begin, "out:" + one.name);
        statements = owner.body.statements;
    } else statements = script(project, file);
    const root = owner?.body ?? { kind: "script", statements };
    const flow = steps(statements, [root]);
    run(flow, begin ? [[begin, "next"]] : []);
    return { file, name, owner, root, nodes, wires, flow, begin };
}

/** Names that stay the same from one graph to the next, so that a node moves instead of being drawn again. `moved` says where a
 *  letter of the text before stands now (edits.js gives it), or null when it is gone. */
export function nameNodes(graph, before = null, moved = (at) => at) {
    const old = new Map();
    for (const node of before?.nodes ?? []) {
        const at = moved(node.at);
        if (at !== null) old.set(node.letter + at, node.id);
    }
    const taken = new Set(old.values());
    for (const node of graph.nodes) {
        node.id = old.get(node.letter + node.at);
        old.delete(node.letter + node.at);
    }
    for (const node of graph.nodes) {
        if (node.id) continue;
        do node.id = `n${++nameNodes.count}`; while (taken.has(node.id));
        node.fresh = true;
    }
    for (const wire of graph.wires) wire.id = `${wire.from.id}.${wire.out}-${wire.to.id}.${wire.into}`;
    return graph;
}
nameNodes.count = 0;

/** The smallest node a letter of the text belongs to. */
export function nodeAt(graph, at) {
    let best = null;
    for (const node of graph.nodes) if (node.start <= at && at <= node.end && (!best || node.end - node.start <= best.end - best.start)) best = node;
    return best;
}

/** The function of a file a letter belongs to, or null. */
export const functionAt = (project, file, at) => project.files[file]?.items.find((item) => item.kind === "fun" && item.start <= at && at <= item.end)?.own.name ?? null;

/** Who calls whom, in the whole program: a list of { from: { file, name }, to: { file, name } }, `name` null for a script. */
export function callsOf(project) {
    const list = [];
    const look = (file, name, start, end) => {
        const words = cut(project.texts[file].slice(start, end));
        words.forEach((word, i) => {
            const known = word.kind === "name" && words[i + 1]?.text === "(" && words[i - 1]?.text !== "fun" && words[i - 1]?.text !== "." && project.functions.get(word.text);
            if (known && !list.some((one) => one.from.file === file && one.from.name === name && one.to.name === known.name)) list.push({ from: { file, name }, to: { file: known.file, name: known.name } });
        });
    };
    for (const [file, tree] of Object.entries(project.files)) for (const item of tree.items) {
        if (item.kind === "fun") look(file, item.own.name, item.body.start, item.end); else if (!DECLARED.has(item.kind)) look(file, null, item.start, item.end);
    }
    return list;
}
