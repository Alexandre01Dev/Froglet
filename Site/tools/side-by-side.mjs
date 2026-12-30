// Writes shell/pairs.flet from data/side-by-side/: what the pages show of each program, and what it said when it was run.
//
//   node Site/tools/side-by-side.mjs            writes it
//   node Site/tools/side-by-side.mjs --check    says whether it is the one that the data give (exit code 1 when it is not)
import fs from "node:fs";
import path from "node:path";
import { cases, NAMES } from "../data/side-by-side/cases.mjs";
import { textOf } from "../data/side-by-side/check.mjs";

const site = path.join(import.meta.dirname, ".."), out = path.join(site, "shell", "pairs.flet");
const recorded = JSON.parse(fs.readFileSync(path.join(site, "data", "side-by-side", "recorded.json"), "utf8"));
const text = (value) => JSON.stringify(value).replaceAll("$", "\\$"), list = (values) => (values.length === 0 ? "NONE" : `[${values.join(", ")}]`);

/** The lines that are shown, back at the left edge, with "…" where some are left out. */
function shown(show, program) {
    if (!show) return program.trimEnd();
    return show.map((part) => {
        const lines = part.split("\n"), edge = Math.min(...lines.filter((line) => line.trim()).map((line) => /^ */.exec(line)[0].length));
        return lines.map((line) => line.slice(edge)).join("\n");
    }).join("\n…\n");
}
const fileName = (side, turn) => path.basename(turn.file ?? side.file).replace(/\.txt$/, "");
function turn(one, side, language, [id, it]) {
    const seen = recorded.seen[`${one.id}/${id}/${language}`];
    if (!seen) throw Error(`data/side-by-side/recorded.json knows nothing of ${one.id}/${id}/${language}: run check.mjs --record`);
    const program = textOf(side, it), short = shown(it.show, program);
    // The words that answer each other are looked for in what is shown: one that a turn has changed is left out.
    return `Turn(id: ${text(id)}, file: ${text(fileName(side, it))}, shows: ${text(short)}, program: ${text(program.trimEnd())}, prints: ${text(seen.prints ?? "")}, refused: ${text(seen.refused ?? "")}, says: ${text(seen.says ?? "")}, running: ${seen.running === true}, warned: ${text(seen.warned ?? "")})`;
}
const side = (one, it, language) => `Side(language: ${text(language)}, name: ${text(NAMES[language])}, marks: ${list((it.marks ?? []).map(text))}, ours: ${list((it.ours ?? []).map(text))}, turns: [\n            ${Object.entries(it.turns).map((each) => turn(one, it, language, each)).join(",\n            ")}])`;

const file = `// Written by tools/side-by-side.mjs from data/side-by-side/: change the programs there, run check.mjs, then this tool.
//
// A pair is one small task in Froglet and beside it in other languages. A turn is what the reader can choose in it, and says what
// the program printed, or how it was refused. marks and ours are the words that answer each other, on their side and on ours.
export record Turn { id: String, file: String, shows: String, program: String, prints: String, refused: String, says: String, running: Bool, warned: String }
export record Side { language: String, name: String, marks: List<String>, ours: List<String>, turns: List<Turn> }
export record Pair { id: String, given: String, guide: String, froglet: Side, beside: List<Side> }

export const SEEN = ${text(recorded.date)};

const NONE: List<String> = [];
const ALONE: List<Side> = [];
const PAIRS: List<Pair> = [
${cases.map((one) => `    Pair(id: ${text(one.id)}, given: ${text(one.given ?? "")}, guide: ${text(one.guide ?? "")},
        froglet: ${side(one, one.froglet, "froglet")},
        beside: ${one.beside.length === 0 ? "ALONE" : `[\n        ${one.beside.map((it) => side(one, it, it.language)).join(",\n        ")}]`})`).join(",\n")}
];

export fun pair(id: String): Pair {
    for (one in PAIRS) { if (one.id == id) { return one; } }
    throw Error("SITE", "no such pair: " + id);
}

export fun sideOf(one: Pair, language: String): Side {
    for (it in one.beside) { if (it.language == language) { return it; } }
    return one.froglet;
}

// The turn of a side, or its first one when it has none of that name.
export fun turnOf(side: Side, id: String): Turn {
    for (it in side.turns) { if (it.id == id) { return it; } }
    return side.turns[0];
}
`;
const written = [[out, file, "shell/pairs.flet"]];
if (process.argv.includes("--check")) {
    const old = written.filter(([place, text]) => !fs.existsSync(place) || fs.readFileSync(place, "utf8") !== text).map(([, , name]) => name);
    console.log(old.length === 0 ? "shell/pairs.flet is up to date" : `${old.join(" and ")}: not what data/side-by-side/ gives, run node Site/tools/side-by-side.mjs`);
    process.exitCode = old.length === 0 ? 0 : 1;
} else for (const [place, text, name] of written) { fs.writeFileSync(place, text); console.log(`${name}: ${text.length} characters`); }
