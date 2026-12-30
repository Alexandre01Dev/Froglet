// Writes shell/pieces.flet: the programs of data/written/, the Froglet that frog writes from them, and what they print.
// The home page shows them in "Code that writes code" and "Create your own compiled language". Each program is run in a folder of
// its own, outside the repository. The grammars of mini-C and mini-Go are those of Examples/modular/kernels, as Git has them. The
// files that these grammars include go to home/kernel-parts.js, for the reader who changes a program in the page.
//
//   node Site/tools/written.mjs [--frog <frog>] [--derive <frog>]            runs them and writes the two files
//   node Site/tools/written.mjs --check [--frog <frog>] [--derive <frog>]    says whether they are what frog gives (exit code 1 when they are not)
//
// --derive names a frog that knows "derive", when the one of the site does not yet.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { WORDS, keep, owner } from "../home/deriving.js";

const site = path.join(import.meta.dirname, ".."), data = path.join(site, "data", "written"), out = path.join(site, "shell", "pieces.flet");
const named = (name) => (process.argv.includes(name) ? process.argv[process.argv.indexOf(name) + 1] : undefined);
const frog = named("--frog") ?? process.env.FROG ?? "frog", derives = named("--derive") ?? frog;
const KERNELS = "Examples/modular/kernels/", parts = path.join(site, "home", "kernel-parts.js");
/** mini-C and mini-Go: the folder, the language, its program, and the parts of the grammar that it includes. */
const SMALL = [["mini-c", "minic", "jump.minic", ["sum.fgram", "int32.fgram", "int32.flet", "pointer.fgram", "pointer.flet", "goto.fgram"]],
    ["mini-go", "minigo", "pond.minigo", ["sum.fgram", "native-int.fgram", "slice.fgram", "slice.flet"]]];
const root = fs.mkdtempSync(path.join(os.tmpdir(), "written-"));

/** A file of the examples, as Git has it: a checkout may leave the folder out. */
const kept = (name) => spawnSync("git", ["show", `HEAD:${KERNELS}${name}`], { cwd: path.join(site, ".."), encoding: "utf8" }).stdout;
/** The same, with its record Pointer named Address: compiled for a page, a record of that name is taken for an address of C (FLET2006). */
const example = (name) => (name.endsWith(".flet") ? kept(name).replace(/\bPointer\b/g, "Address") : kept(name));

/** What frog says in the folder of a program. A program that frog refuses stops everything. */
function ask(folder, ...args) {
    const said = spawnSync(["derive", "count"].includes(folder) ? derives : frog, args, { cwd: path.join(root, folder), encoding: "utf8" });
    if (said.status !== 0) throw Error(`${folder}: frog ${args.join(" ")}\n${said.stdout}${said.stderr}`);
    return said.stdout.trim();
}
const read = (...names) => fs.readFileSync(path.join(root, ...names), "utf8").trim();

/** The lines that frog added to a program: without those at the start and at the end that were there before. */
function added(program, whole) {
    const old = program.split("\n"), now = whole.split("\n");
    let start = 0, end = 0;
    while (start < now.length && now[start] === old[start]) start++;
    while (end < now.length - start && now.at(-1 - end) === old.at(-1 - end)) end++;
    return now.slice(start, now.length - end).join("\n").trim();
}

try {
    fs.cpSync(data, root, { recursive: true });
    const main = (folder) => read(folder, "main.flet"), run = (folder) => ask(folder, "run", "main.flet");
    /** A program of "derive" and "count", what frog adds to it, and what it prints. */
    const ran = (folder, program) => { fs.writeFileSync(path.join(root, folder, "main.flet"), program); const whole = ask(folder, "syntax", "expand", "main.flet"), last = program.trim().split("\n").at(-1); return { lines: whole.slice(whole.lastIndexOf(last) + last.length).trim(), prints: run(folder) }; };
    const derive = main("derive"), full = ran("derive", derive), made = full.lines.split(/\n\n(?=fun |record )/), own = (word) => made.filter((part) => (/Names/.test(part) ? "FieldNames" : /validate/.test(part) ? "Validate" : "Json") === word).join("\n\n");
    // What the reader can choose in the page: each combination of the words, run, is the same as what the page then shows.
    for (let some = 1; some < 7; some++) {
        const words = WORDS.filter((_, at) => some & (1 << at)), one = ran("derive", keep(derive, words)), prints = derive.split("\n").filter((line) => line.startsWith("print")).map(owner);
        const lines = made.filter((part) => words.some((word) => own(word).includes(part))).join("\n\n"), said = full.prints.split("\n").filter((_, at) => words.includes(prints[at])).join("\n");
        if (one.lines !== lines || one.prints !== said) throw Error(`derive ${words.join(", ")}: frog gives\n${one.lines}\n${one.prints}\nand the page would show\n${lines}\n${said}`);
    }
    const count = main("count"), more = count.replace("score: Int", "score: Int,\n    level: Int"), two = ran("count", count), three = ran("count", more);
    const types = main("types"), cut = types.indexOf("fun table"), end = types.indexOf("\n}\n", cut) + 2;
    const pieces = [
        ["derive", [["main.flet", derive]], WORDS.map((word) => [word, own(word)]), full.prints, "", ""],
        ["count", [["count.flet", read("count", "count", "count.flet")], ["main.flet", count]], [["", two.lines]], two.prints, "", JSON.stringify([more, three.lines, three.prints])],
        ["cycle", [["main.flet", main("cycle")]], [["", added(main("cycle"), ask("cycle", "syntax", "expand", "main.flet"))]], run("cycle"), read("cycle", "cycle", "lower.flet"), ""],
        ["csv", [["frogs.csv", read("csv", "frogs.csv")], ["main.flet", main("csv")]], [["", ask("csv", "lower", "frogs.csv")]], run("csv"), "", ""],
        ["json", [["pond.json", read("json", "pond.json")], ["main.flet", main("json")]], [["", ask("json", "lower", "pond.json")]], run("json"), "", ""],
        ["types", [["main.flet", (types.slice(0, cut).trim() + "\n\n" + types.slice(end).trim())]], [["", types.slice(cut, end).trim()]], run("types"), "", ""],
    ];
    const hidden = {};
    const small = SMALL.map(([folder, language, program, includes]) => {
        hidden[language] = Object.fromEntries(includes.map((name) => [`froglet.kernel/${name}`, example(`froglet.kernel/${name}`)]));
        hidden[language]["project.pad"] = read(folder, "project.pad") + "\n";
        const grammar = `${language}.fgram`, rules = example(grammar);
        fs.mkdirSync(path.join(root, folder, "froglet.kernel"));
        fs.writeFileSync(path.join(root, folder, grammar), rules);
        for (const name of includes) fs.writeFileSync(path.join(root, folder, "froglet.kernel", name), hidden[language][`froglet.kernel/${name}`]);
        return [language, program, read(folder, program), main(folder), grammar, rules.trim(), run(folder)];
    });
    const text = (value) => JSON.stringify(value).replaceAll("$", "\\$"), files = (all) => `[${all.map(([name, code]) => `Sheet(name: ${text(name)}, text: ${text(code)})`).join(", ")}]`;
    const file = `// Written by tools/written.mjs from data/written/: programs, what frog writes from them, and what they print. Do not edit.

export record Sheet { name: String, text: String }
// writer is the function that writes the lines. more is the same program with one more field, what frog writes then, and what it prints.
export record Sheets { id: String, yours: List<Sheet>, its: List<Sheet>, prints: String, writer: String, more: String }

const ALL = [
${pieces.map(([id, yours, its, prints, writer, more]) => `    Sheets(id: ${text(id)}, yours: ${files(yours)}, its: ${files(its)}, prints: ${text(prints)}, writer: ${text(writer)}, more: ${text(more)}),`).join("\n")}
];

export fun sheets(id: String): Sheets {
    for (it in ALL) { if (it.id == id) { return it; } }
    return ALL[0];
}

// A small language: a program written in it, the Froglet that uses it, its grammar, and what the whole prints.
export record Small { id: String, file: String, program: String, main: String, rules: String, grammar: String, prints: String }

const SMALL = [
${small.map(([id, name, program, froglet, rules, grammar, prints]) => `    Small(id: ${text(id)}, file: ${text(name)}, program: ${text(program)}, main: ${text(froglet)}, rules: ${text(rules)}, grammar: ${text(grammar)}, prints: ${text(prints)}),`).join("\n")}
];

export fun small(id: String): Small {
    for (it in SMALL) { if (it.id == id) { return it; } }
    return SMALL[0];
}
`;
    const kernel = `// Written by tools/written.mjs: the files that the grammars of mini-C and mini-Go include, from ${KERNELS}. Do not edit.\nexport const PARTS = ${JSON.stringify(hidden, null, 1)}\n`;
    const written = [[out, file, "shell/pieces.flet"], [parts, kernel, "home/kernel-parts.js"]];
    if (process.argv.includes("--check")) {
        const old = written.filter(([place, whole]) => !fs.existsSync(place) || fs.readFileSync(place, "utf8") !== whole).map(([, , name]) => name);
        console.log(old.length === 0 ? "shell/pieces.flet and home/kernel-parts.js are up to date" : `${old.join(" and ")}: not what frog gives, run node Site/tools/written.mjs`);
        process.exitCode = old.length === 0 ? 0 : 1;
    } else for (const [place, whole, name] of written) { fs.writeFileSync(place, whole); console.log(`${name}: ${whole.length} characters`); }
} finally { fs.rmSync(root, { recursive: true, force: true }); }
