// What the compiler says of a project, in the form of `frog facts --json`: the declarations of each file and the calls they
// make. The page reads it from the texts, with its own small reader (../parse.js). .work/pond/check.mjs compares the two.
import { commentAbove, parse, said } from "../parse.js";

/** The calls of a tree, in the order they run: what stands in the brackets of a call comes before it. */
function* callsIn(tree) {
    if (!tree || typeof tree !== "object") return;
    if (Array.isArray(tree)) { for (const one of tree) yield* callsIn(one); return; }
    for (const [name, part] of Object.entries(tree)) if (name !== "own") yield* callsIn(part);
    if (tree.kind === "call") yield tree;
}

/** The facts of the files, in the order of `files`: [{ path, module, declarations, uses }]. */
export function factsOf(files) {
    const trees = Object.entries(files).map(([path, text]) => ({ path, text, tree: parse(text) })), places = new Map();
    for (const { path, tree } of trees) for (const item of tree.items) if (item.own && ["fun", "record", "enum"].includes(item.kind)) places.set(`${path}#${item.own.name}`, item);
    return trees.map(({ path, text, tree }) => {
        const line = (at) => text.slice(0, at).split("\n").length, declarations = [], uses = [], own = [];
        // A name is one of this file's, or one that an import brought here.
        const known = new Map(tree.items.filter((item) => places.has(`${path}#${item.own?.name}`)).map((item) => [item.own.name, `${path}#${item.own.name}`]));
        for (const item of tree.items) if (item.kind === "import") for (const { name } of item.names) known.set(name, `${item.path.replaceAll(".", "/")}.flet#${name}`);
        for (const item of tree.items) {
            const from = item.kind === "fun" ? `${path}#${item.own.name}` : `${path}#`;
            if (known.get(item.own?.name) === `${path}#${item.own?.name}` && ["fun", "record", "enum"].includes(item.kind)) {
                const doc = said(commentAbove(text, item.start)).join("\n"), body = item.body?.start ?? item.end;
                declarations.push({ id: `${path}#${item.own.name}`, kind: item.kind === "fun" ? "function" : item.kind, name: item.own.name, line: line(item.start), endLine: line(item.end), signature: item.kind === "fun" ? text.slice(item.start, body).trim() : `${item.exported ? "export " : ""}${item.kind} ${item.own.name}`, ...(doc ? { doc } : {}), exported: item.exported });
            }
            if (item.kind === "import") continue;
            for (const call of callsIn(item.kind === "fun" ? item.body : item)) {
                const to = known.get(call.name);
                // What the file does by itself comes before what its functions do.
                const list = item.kind === "fun" ? uses : own;
                if (to && places.get(to)?.kind === "fun") list.push({ from, to, kind: "call", line: line(call.start) });
                else if (call.name === "print") list.push({ from, to: "host:std.print", kind: "host", line: line(call.start) });
            }
        }
        return { path, module: path.replace(/\.flet$/, "").replaceAll("/", "."), declarations, uses: [...own, ...uses] };
    });
}

/** The facts of a project seen by its files only, from compiler.json: [path, lines, [index, line, …]] for each file, the
 *  indexes being those of the files it imports. */
export const fileFacts = ({ files }) => files.map(([path, lines, links]) => ({
    path, lines, module: path.replace(/\.flet$/, "").replaceAll("/", "."),
    uses: Array.from({ length: links.length / 2 }, (_, i) => ({ from: `${path}#`, to: files[links[i * 2]][0], kind: "include", line: links[i * 2 + 1] })),
}));
