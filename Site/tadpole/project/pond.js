// pond's questions about a project, answered from its facts (facts.js) as pond answers them: which links it follows and in
// which order is src/verbs.rs, the text is src/cli.rs, what an agent receives is src/pond_mcp.rs. .work/pond/check.mjs asks
// the same questions to the SQL of pond itself, and compares the answers letter for letter.
const { log, max, round } = Math;

/** The order in which frog reads the files, and pond numbers what it finds: the files of a folder, then its folders, the last first. */
const read = (a, b) => {
    const x = a.path.split("/"), y = b.path.split("/"), i = x.findIndex((part, n) => part !== y[n]), file = i === x.length - 1;
    return i < 0 ? 0 : file !== (i === y.length - 1) ? (file ? -1 : 1) : (x[i] < y[i]) === file ? -1 : 1;
};
const isTest = (path) => path.endsWith("_test.flet");

/** pond gives fifty results at once, and says how many there are. */
const PAGE = 50;

export class Pond {
    constructor(facts, folder) {
        const nodes = new Map(), links = new Map();
        const node = (id, made = {}) => nodes.get(id) ?? nodes.set(id, { id, order: nodes.size, kind: id.split(":")[0], name: id.slice(id.indexOf(":") + 1), ...made }).get(id);
        for (const { path, module, declarations = [], uses, lines } of [...facts].sort(read)) {
            // Another file may have named it before: its number stays.
            Object.assign(node(path), { kind: "file", name: path.split("/").at(-1), module, file: path, lines });
            for (const one of declarations) Object.assign(node(one.id), { kind: one.kind, name: one.name, module, file: path, line: one.line, endLine: one.endLine, signature: one.signature, doc: one.doc ?? "", test: isTest(path) && one.name.startsWith("test") });
            for (const { from, to, kind, line } of uses) {
                const src = node(from.replace(/#$/, "")), dst = node(to), key = `${src.id} ${dst.id}`, known = links.get(key);
                if (known) known.count++; else links.set(key, { src, dst, edge: kind, file: path, line, count: 1 });
            }
        }
        Object.assign(this, { folder, files: facts.length, nodes, links: [...links.values()].sort((a, b) => (a.file === b.file ? a.line - b.line || a.dst.order - b.dst.order : a.file < b.file ? -1 : 1)) });
    }
    /** pond uses: who calls it. */
    uses(id) { return this.body(id, this.links.filter((link) => link.dst.id === id).map(({ src, edge, file, line, count }) => ({ symbol: src, edge, file, line, ...(count > 1 ? { count } : {}) }))); }
    /** pond calls: what it calls. */
    calls(id) { return this.body(id, this.links.filter((link) => link.src.id === id).map(({ dst, edge, file, line }) => ({ symbol: dst, edge, file, line }))); }
    /** pond impact: what a change of it can reach, the nearest first, and the tests to run. */
    impact(id, depth = 4) {
        const seen = new Set([id]), line = [[this.nodes.get(id), 0]], results = [];
        for (const [at, steps] of line) for (const { src } of steps < depth ? this.links.filter((link) => link.dst === at) : []) {
            if (seen.has(src.id)) continue;
            seen.add(src.id);
            line.push([src, steps + 1]);
            results.push({ symbol: src, depth: steps + 1 });
        }
        const files = [...new Set(results.map(({ symbol }) => symbol.file))].sort(), tests = files.filter(isTest).map((file) => ({ file, tests: results.filter(({ symbol }) => symbol.file === file && symbol.test).map(({ symbol }) => symbol.name).sort() }));
        return this.body(id, results, { depth, files, tests });
    }
    /** `all` are the results without the limit: for the drawing, not a part of the answer. */
    body(id, results, more = {}) { return page({ symbol: this.nodes.get(id), ...more }, results); }
    /** pond find: what may already do it, by its name, its place, its signature and its comment, the best first (bm25). */
    find(what) {
        const cut = (text) => text.toLowerCase().normalize("NFD").replace(/\p{M}/gu, "").match(/[\p{L}\p{N}_]+/gu) ?? [], apart = (name) => name.replace(/([\p{Ll}\d])(?=\p{Lu})/gu, "$1 ").replace(/[_.:-]/g, " ").toLowerCase();
        const asked = apart(what).split(/\s+/).filter((word) => new TextEncoder().encode(word).length > 1).map((word) => cut(word.replace(/[^\p{L}\p{N}]/gu, ""))[0]).filter(Boolean), fits = (word) => (word.length > 2 ? (one) => one.startsWith(word) : (one) => one === word);
        const rows = [...this.nodes.values()].filter((node) => node.kind !== "file").map((node) => ({ node, columns: (node.kind === "host" ? ["print print", "", "", ""] : [`${node.name} ${apart(node.name)}`, `${node.module}.${node.name}`, node.signature, node.doc]).map(cut) }));
        rows.push({ node: { kind: "package" }, columns: [cut(`${this.folder} ${apart(this.folder)}`)] });
        const long = (row) => row.columns.reduce((sum, column) => sum + column.length, 0), middle = rows.reduce((sum, row) => sum + long(row), 0) / rows.length;
        const words = asked.map((word) => { const met = rows.filter(({ columns }) => columns.some((column) => column.some(fits(word)))).length, worth = log((rows.length - met + .5) / (met + .5)); return { fits: fits(word), worth: worth > 0 ? worth : 1e-6 }; });
        const score = (row) => words.reduce((sum, word) => { const often = row.columns.reduce((all, column, i) => all + column.filter(word.fits).length * [10, 5, 2, 1][i], 0); return sum + word.worth * (often * 2.2 / (often + 1.2 * (.25 + .75 * long(row) / middle))); }, 0);
        const results = rows.filter(({ node }) => node.signature).map((row) => ({ row, score: score(row) })).filter((one) => one.score > 0).sort((a, b) => b.score - a.score || a.row.node.order - b.row.node.order);
        return page({ query: what }, results.map(({ row, score: worth }) => ({ symbol: { ...row.node, says: row.node.doc.split("\n")[0] }, score: round(worth * 100) / 100, where: "project" })));
    }
    /** What an agent receives from the tool pond_<command>. */
    json(command, body) {
        const symbol = ({ id, kind, name, module, file, line, endLine, signature, says }) => ({ id, kind, name, ...(file ? { module, file, ...(line ? { line, end_line: endLine } : {}) } : {}), ...(signature ? { signature } : {}), ...(says ? { doc: says } : {}) });
        const own = (value, key) => (key === "symbol" ? symbol(value) : value), walk = (value, key) => (Array.isArray(value) ? value.map((one) => walk(one)) : value && typeof value === "object" && key !== "symbol" ? Object.fromEntries(Object.entries(value).map(([name, one]) => [name, walk(one, name)])) : own(value, key));
        return { pond: 1, command, index: { files: this.files, read: 0 }, ...walk(body) };
    }
}

const page = (head, all) => Object.defineProperty({ ...head, results: all.slice(0, PAGE), total: all.length, offset: 0, truncated: all.length > PAGE }, "all", { value: all });

/** `function outside.sky.rains  outside/sky.flet:7`. */
export const symbolText = ({ kind, name, module, file, line }) => `${kind} ${module && kind !== "file" ? `${module}.` : ""}${name}${file ? `  ${file}${line ? `:${line}` : ""}` : ""}`;

/** What pond prints in a terminal: its lines, each with the step it belongs to, 0 for the first one. */
export function textOf(command, body) {
    const more = body.truncated ? [{ step: 9, text: `… ${body.total - body.results.length} more (--offset ${body.results.length})` }] : [];
    const many = (count, word) => `${count} ${word}${count === 1 ? "" : "s"}`;
    if (command === "impact") return [
        { step: 0, text: `Changing ${symbolText(body.symbol)} can reach ${many(body.total, "declaration")} in ${many(body.files.length, "file")}:` },
        ...body.results.map(({ symbol, depth }) => ({ step: depth, text: `${"  ".repeat(depth)}${symbolText(symbol)}`, id: symbol.id })),
        ...more,
        ...(body.tests.length > 0 ? [{ step: 9, text: "Tests to run:" }, ...body.tests.map(({ file, tests }) => ({ step: 9, text: `  frog test ${file}${tests.length > 0 ? `   (${tests.join(", ")})` : ""}`, test: file }))] : []),
    ];
    if (command === "find") return body.results.length === 0 ? [{ step: 0, text: `nothing matches “${body.query}”` }] : body.results.flatMap(({ symbol, where }) => [{ step: 1, text: `${symbolText(symbol)}   [${where}]`, id: symbol.id }, { step: 1, text: `    ${symbol.signature}` }, ...(symbol.says ? [{ step: 1, text: `    /// ${symbol.says}` }] : [])]);
    return [
        { step: 0, text: `${symbolText(body.symbol)} — ${many(body.total, command === "uses" ? "use" : "call")}` },
        ...body.results.map(({ symbol, edge, file, line }) => ({ step: 1, text: `  ${`${file}:${line}`.padEnd(28)} ${command === "uses" ? symbolText(symbol) : `${symbol.kind} ${symbol.name}`} (${edge})`, id: symbol.id })),
        ...more,
    ];
}
