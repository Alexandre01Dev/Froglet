// Checks the small Tadpole of the page /tadpole (Site/tadpole) and the programs it shows:
//
//   node Site/tools/tadpole-check.mjs                 a text gives a graph and the graph the same text; each gesture gives
//                                                     the text it must
//   node Site/tools/tadpole-check.mjs --frog <path>   the same, then `frog check` on every program and on every text a
//                                                     gesture gives, and `frog run` on the programs of the stage and
//                                                     on what the sentences above them ask for
//   … --frog <path> --write                           writes Site/tadpole/runs.js: how these programs run, step by step
//
// `frog run` needs the runtime of Froglet: when this frog comes without it, FROG_REPO_ROOT names a checkout of Froglet.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { apply, between, insert, move, remove, rename, sign, spotOf, toolbox, write } from "../tadpole/edits.js";
import { careful, examples, inn, proposal } from "../tadpole/examples.js";
import { callsOf, graphOf, nameNodes, readProject, script } from "../tadpole/graph.js";
import { layout } from "../tadpole/layout.js";
import { MARK, marked, stepsOf, walk } from "../tadpole/walk.js";
import { wayOf } from "../tadpole/wires.js";

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const frog = process.argv.includes("--frog") ? process.argv[process.argv.indexOf("--frog") + 1] : "";
let done = 0;
const wrong = [];
const same = (what, found, wanted) => {
    done++;
    if (found !== wanted) wrong.push(`${what}\n  wanted: ${JSON.stringify(wanted)}\n  found:  ${JSON.stringify(found)}`);
};

/** The words of the page in a language: the attributes of its element data-tadpole-words. */
function wordsOf(language) {
    const text = fs.readFileSync(path.join(site, "content", language, "tadpole.fletx"), "utf8");
    const element = /<div[^>]*data-tadpole-words=""[^>]*>/.exec(text)?.[0] ?? "";
    return Object.fromEntries([...element.matchAll(/\sdata-say-([\w-]+)="([^"]*)"/g)].map(([, name, said]) => [name.replace(/-(\w)/g, (_, letter) => letter.toUpperCase()), said.replaceAll("&amp;", "&").replaceAll("&quot;", '"')]));
}
const languages = fs.readdirSync(path.join(site, "content")).filter((language) => fs.existsSync(path.join(site, "content", language, "tadpole.fletx")));
const programs = []; // { name, files, entry }: what frog reads at the end

// ---- 1. A text gives a graph, and what the graph holds gives the text again.
const measure = (text, kind) => text.length * { title: 7.6, code: 6.6, label: 6.6, field: 7.5 }[kind];
function graphsOf(files) {
    const project = readProject(files);
    return Object.keys(files).flatMap((file) => [null, ...project.files[file].items.filter((item) => item.kind === "fun").map((item) => item.own.name)].map((name) => nameNodes(graphOf(project, file, name))));
}
/** The boxes a way with round corners passes behind. A curve meets none: wayOf looks at that itself. */
function behind(way, nodes) {
    if (way.includes("C")) return [];
    const all = [...way.matchAll(/[MQ]([-\d.]+),([-\d.]+)/g), [...way.matchAll(/L([-\d.]+),([-\d.]+)/g)].at(-1)].map(([, x, y]) => [+x, +y]), { max, min } = Math;
    return nodes.filter((one) => all.slice(1).some(([x, y], i) => max(x, all[i][0]) > one.x + 2 && min(x, all[i][0]) < one.x + one.w - 2 && max(y, all[i][1]) > one.y + 2 && min(y, all[i][1]) < one.y + one.h - 2)).map((one) => one.title);
}
function roundTrip(what, files, shown = true) {
    const graphs = graphsOf(files);
    for (const [file, text] of Object.entries(files)) {
        // Every pin that holds a text or a variable writes it again, and so does every sign.
        const ops = graphs.filter((graph) => graph.file === file).flatMap((graph) => graph.nodes.flatMap((node) => [
            ...node.inputs.filter((pin) => pin.variable || !pin.wired).map((pin) => ({ start: pin.value.start, end: pin.value.end, text: pin.variable || text.slice(pin.value.start, pin.value.end) })),
            ...(node.sign ? [{ start: node.sign.start, end: node.sign.end, text: node.sign.text }] : []),
        ]));
        same(`${what}: ${file}, text to graph to text`, apply(text, ops).text, text);
        const sorted = ops.sort((a, b) => a.start - b.start);
        same(`${what}: ${file}, no letter belongs to two pins`, sorted.every((op, i) => i === 0 || sorted[i - 1].end <= op.start), true);
    }
    for (const graph of graphs) for (const [width, height] of [[820, Infinity], [440, Infinity], [780, 290]]) {
        layout(graph, { measure, width, height });
        const over = graph.nodes.flatMap((a, i) => graph.nodes.slice(i + 1).filter((b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h).map((b) => `${a.title}/${b.title}`));
        same(`${what}: ${graph.name ?? "script"} at ${width}, no node on another`, over.join(), "");
        same(`${what}: ${graph.name ?? "script"} at ${width}, every wire has a way`, graph.wires.every((wire) => /^M[-\d.]+,[-\d.]+[CLQ]/.test(wayOf(wire, graph.nodes)) && !wayOf(wire, graph.nodes).includes("NaN")), true);
        // In what a visitor made, only the ways back of the loops are held to it: another wire may find no free line.
        same(`${what}: ${graph.name ?? "script"} at ${width}, no wire passes behind a box`, graph.wires.filter((wire) => shown || wire.kind === "loop").flatMap((wire, i) => behind(wayOf(wire, graph.nodes, i % 3), graph.nodes)).join(), "");
    }
    return graphs;
}
for (const language of languages) {
    const say = wordsOf(language);
    for (const one of examples(say)) {
        roundTrip(`${language}, ${one.id}`, one.files);
        same(`${language}, ${one.id}: every title is written`, Object.values(one.files).some((text) => text.includes("undefined")), false);
        programs.push({ name: `${language}-${one.id}`, files: one.files, entry: one.entry });
    }
    roundTrip(`${language}, inn`, inn(say));
    programs.push({ name: `${language}-inn`, files: inn(say), entry: "main.flet" });
}
{
    const { file, before, after } = proposal();
    same("what the agent proposes adds lines", after.length > before.length, true);
    roundTrip("proposal", { [file]: after });
    programs.push({ name: "proposal", files: { [file]: after }, entry: file });
}
programs.push({ name: "careful", files: careful(), entry: "dive.flet" });
roundTrip("careful", careful());
// What a visitor can make of the loop: a choice in it, a loop in it.
const longer = (more) => ({ "cross.flet": examples(wordsOf("en")).find((one) => one.id === "loop").files["cross.flet"].replace(`print("Hop! Leaf", jumps)\n`, `print("Hop! Leaf", jumps)\n${more.split("\n").map((line) => `    ${line}\n`).join("")}`) });
for (const [name, more] of [["a choice in a loop", `if (jumps > 1) {\n    print("Yes")\n}`], ["a loop in a loop", `for (turn in 0..2) {\n    print(turn)\n}`], ["both ways in a loop", `if (jumps > 1) {\n    print("Yes")\n} else {\n    print("No")\n}\nprint("Again", jumps, 7)`]]) {
    roundTrip(name, longer(more), false);
    programs.push({ name: name.replaceAll(" ", "-"), files: longer(more), entry: "cross.flet" });
}

// ---- 2. The graphs are those of Tadpole. These five functions were opened in Tadpole itself, and their boxes counted there.
const counted = {
    choice: { shows: "next", entry: "mood.flet", files: { "mood.flet": `/// What a frog feels like
enum Mood { Hungry, Sleepy, Playful }

/// What Lily does next
fun next(mood: Mood) {
    match (mood) {
        Mood.Hungry => {
            print("Lily catches a fly")
        }
        Mood.Sleepy => {
            print("Lily naps on a leaf")
        }
        Mood.Playful => {
            print("Lily jumps over Mint")
        }
    }
}

next(Mood.Sleepy)
` } },
    loop: { shows: "cross", entry: "cross.flet", files: { "cross.flet": `/// Lily crosses the pond
fun cross(leaves: Int): Int {
    var jumps = 0
    while (jumps < leaves) {
        jumps = jumps + 1
        print("Hop! Leaf", jumps)
    }
    return jumps
}

print("Lily needed", cross(3), "jumps")
` } },
    calls: { shows: "lunch", entry: "lunch.flet", files: { "lunch.flet": `/// The flies a frog catches
fun caught(jumps: Int, luck: Int): Int {
    return jumps * luck
}

/// The share of each frog
fun shared(flies: Int, frogs: Int): Int {
    return flies / frogs
}

/// Lily jumps, then shares
fun lunch(jumps: Int): Int {
    return shared(caught(jumps, 3), 2)
}

print("Each frog eats", lunch(4), "flies")
` } },
    files: { shows: "play", entry: "main.flet", files: { "main.flet": `import pond.{Leaf, canReach}

/// Lily tries the big leaf
fun play(reach: Int) {
    var leaf = Leaf(name: "the big leaf", distance: 3)
    if (canReach(leaf, reach)) {
        print("Lily lands on", leaf.name)
    } else {
        print("Splash!")
    }
}

play(4)
play(2)
`, "pond.flet": `/// A leaf for one frog
export record Leaf { name: String, distance: Int }

/// Can a frog reach this leaf?
export fun canReach(leaf: Leaf, reach: Int): Bool {
    return leaf.distance <= reach
}
` } },
    mistake: { shows: "dinner", entry: "dinner.flet", files: { "dinner.flet": `/// Gives flies to a frog
fun feed(frog: String, flies: Int): Int {
    print(frog, "eats", flies, "flies")
    return flies
}

/// The dinner of one frog
fun dinner(name: String, count: Int): Int {
    return feed(name, count)
}

print(dinner("Mint", 2))
` } },
};
const { choice, loop, calls, files, mistake } = counted, say = wordsOf("en");
for (const [name, one] of Object.entries(counted)) { roundTrip(`counted, ${name}`, one.files); programs.push({ name: `counted-${name}`, files: one.files, entry: one.entry }); }
const open = (one, name = one.shows, file = one.entry) => {
    const project = readProject(one.files), graph = nameNodes(graphOf(project, file, name)), text = one.files[file];
    const node = (title, i = 0) => graph.nodes.filter((other) => other.title === title || other.code === title)[i] ?? wrong.push(`${file}: no node ${title}`);
    return { project, graph, text, file, files: one.files, node };
};
for (const [one, count] of [[choice, 5], [loop, 7], [calls, 4], [files, 7], [mistake, 3]]) same(`${one.entry}: its nodes`, open(one).graph.nodes.length, count);
// The five programs of the stage, from their first line.
const [stageChoice, stageLoop, stageCalls, stageFiles, stageMistake] = examples(say).map((one) => open(one, null));
same("the stage: its nodes", [stageChoice, stageLoop, stageCalls, stageFiles, stageMistake].map((one) => one.graph.nodes.length).join(), "5,6,4,5,3");
{
    const { graph, node } = open(loop), ways = (kind) => graph.wires.filter((wire) => wire.kind === kind).map((wire) => `${wire.from.title}.${wire.out} > ${wire.to.title}`).join(", ");
    same("loop: the run order", ways("run"), "Lily crosses the pond.next > Set jumps, Set jumps.next > While, While.body > Set jumps, Set jumps.next > print, While.next > Return");
    same("loop: the way back", ways("loop"), "print.next > While");
    same("loop: what the question compares", node("Compare").inputs.map((pin) => pin.variable).join(), "jumps,leaves");
    same("loop: the value given back is the first jumps", graph.wires.find((wire) => wire.to === node("Return") && wire.kind === "value").from === node("Set jumps", 0), true);
    same("loop: the value printed is the one of the loop", graph.wires.find((wire) => wire.to === node("print") && wire.kind === "value").from === node("Set jumps", 1), true);
}
same("files: a node of another file says so", open(files).node("canReach").file, "pond.flet");
same("inn: who calls rains", callsOf(readProject(inn(say))).filter((call) => call.to.name === "rains").map((call) => call.from.name).join(), "hunt,leafFor,price");

// ---- 3. Each gesture writes what it must, and taking it back gives the text of before.
let number = 0;
function gesture(what, at, edit, wanted) {
    if (!edit?.ops) { same(what, edit, "an edit"); return null; }
    const { text } = at, result = apply(text, edit.ops);
    same(what, result.text, wanted);
    const back = between(result.text, text);
    same(`${what}: undone`, apply(result.text, back).text, text);
    // The nodes that were there keep their names, so that they move instead of being drawn again.
    const files = { ...at.files, [at.file]: result.text };
    let after = null;
    try { after = nameNodes(graphOf(readProject(files), at.file, at.renamed ?? at.graph.name), at.graph, result.moved); } catch (error) { wrong.push(`${what}: ${error.message}`); return null; }
    roundTrip(what, files);
    if (at.checked !== false) programs.push({ name: `gesture-${String(++number).padStart(2, "0")}`, files, entry: at.entry ?? at.file });
    return { ...at, text: result.text, graph: after, files, before: at.graph, ranges: result.ranges };
}
const pin = (node, name) => node.inputs.find((one) => one.name === name) ?? node.inputs[name];
{
    const at = open(choice, null), after = gesture("choose a mood", at, write(at.file, at.node("next"), pin(at.node("next"), "mood"), "Mood.Playful"), at.text.replace("next(Mood.Sleepy)", "next(Mood.Playful)"));
    same("choose a mood: the place shown in the code", after.text.slice(after.ranges[0].start, after.ranges[0].end), "Mood.Playful");
    same("choose a mood: the node stays the same", after.graph.nodes[0].id, at.graph.nodes[0].id);
    same("the values of an enum", pin(at.node("next"), "mood").choices.join(), "Mood.Hungry,Mood.Sleepy,Mood.Playful");
    same("the same value writes nothing", write(at.file, at.node("next"), pin(at.node("next"), "mood"), " Mood.Sleepy "), null);
}
{
    const at = open(loop, null), call = at.node("cross");
    gesture("write a number", at, write(at.file, call, pin(call, "leaves"), "5"), at.text.replace("cross(3)", "cross(5)"));
}
{
    const at = open(loop);
    gesture("another sign", at, sign(at.file, at.node("Compare"), "<="), at.text.replace("jumps < leaves", "jumps <= leaves"));
    gesture("arithmetic stays text", at, write(at.file, at.node("Set jumps", 1), pin(at.node("Set jumps", 1), 0), "jumps + 2"), at.text.replace("jumps + 1", "jumps + 2"));
    const up = gesture("a statement goes first in its loop", at, move(at.file, at.text, at.node("print"), spotOf(at.graph, at.node("While"), "body")),
        at.text.replace(`        jumps = jumps + 1\n        print("Hop! Leaf", jumps)\n`, `        print("Hop! Leaf", jumps)\n        jumps = jumps + 1\n`));
    same("a statement that moves keeps its node", up.graph.nodes.find((node) => node.title === "print").id, at.node("print").id);
    gesture("a statement leaves its loop", at, move(at.file, at.text, at.node("print"), spotOf(at.graph, at.node("While"), "next")),
        at.text.replace(`        print("Hop! Leaf", jumps)\n    }\n`, `    }\n    print("Hop! Leaf", jumps)\n`));
    same("a statement does not go inside itself", move(at.file, at.text, at.node("While"), spotOf(at.graph, at.node("Set jumps", 1), "next")), null);
    same("a statement that is already there does not move", move(at.file, at.text, at.node("print"), spotOf(at.graph, at.node("Set jumps", 1), "next")), null);
    gesture("delete a node", at, remove(at.file, at.text, at.node("print")), at.text.replace(`        print("Hop! Leaf", jumps)\n`, ""));
    const spot = spotOf(at.graph, at.node("Set jumps", 0), "next"), tools = toolbox(at.project, at.file, at.graph, spot);
    same("the toolbox after the first node", tools.map((tool) => tool.title).join(), "print,Branch,While,For each,Set flies,Return");
    for (const tool of tools.slice(0, 5)) gesture(`add ${tool.title}`, at, insert(at.file, at.text, spot, tool.text), at.text.replace("    var jumps = 0\n", `    var jumps = 0\n${tool.text.replace(/\t/g, "    ").split("\n").map((line) => "    " + line).join("\n")}\n`));
    gesture("rename a function", { ...at, renamed: "travel" }, rename(at.file, at.text, "cross", "travel"), at.text.replace("fun cross(", "fun travel(").replace("cross(3)", "travel(3)"));
}
{
    const at = open(calls), caught = at.node("caught");
    gesture("pull a wire to a pin", at, write(at.file, caught, pin(caught, "luck"), "jumps"), at.text.replace("caught(jumps, 3)", "caught(jumps, jumps)"));
    gesture("a wire takes the place of a node", at, write(at.file, at.node("shared"), pin(at.node("shared"), "flies"), "jumps"), at.text.replace("shared(caught(jumps, 3), 2)", "shared(jumps, 2)"));
    same("a name that is taken", rename(at.file, at.text, "caught", "shared").taken, "shared");
}
{
    const at = { ...open(files, "canReach", "pond.flet"), entry: "main.flet" };
    gesture("a change in the other file", at, sign(at.file, at.node("Compare"), ">"), at.text.replace("leaf.distance <= reach", "leaf.distance > reach"));
    const main = open(files), branch = main.node("Branch"), print = main.node("print", 1);
    gesture("a statement goes to the other way out", main, move(main.file, main.text, print, spotOf(main.graph, branch, "yes")),
        main.text.replace(`        print("Lily lands on", leaf.name)\n    } else {\n        print("Splash!")\n    }`, `        print("Splash!")\n        print("Lily lands on", leaf.name)\n    } else {\n    }`));
    const tools = toolbox(main.project, main.file, main.graph, spotOf(main.graph, main.node("Set leaf"), "next"), { variable: "leaf", type: "Leaf" });
    same("what takes a leaf", tools.map((tool) => tool.text).join(" | "), "canReach(leaf, reach) | print(leaf) | var other = leaf");
}
{
    const at = open(mistake), feed = at.node("feed");
    gesture("a word where a number goes", { ...at, checked: false }, write(at.file, feed, pin(feed, "flies"), "name"), at.text.replace("feed(name, count)", "feed(name, name)"));
}
// What the sentences above the stage ask for. `promised` is what frog must print then.
const promised = [];
{
    const promise = (what, at, edit, wanted, prints) => { const after = gesture(what, at, edit, wanted); if (after) promised.push({ name: what.replace(/\W+/g, "-"), files: after.files, entry: at.file, prints }); };
    const mood = stageChoice.node("Set mood"), question = stageLoop.node("Compare"), caught = stageCalls.node("caught"), leaf = stageFiles.node("Set leaf"), feed = stageMistake.node("feed");
    same("the values of the first box", pin(mood, 0).choices.join(), "Mood.Hungry,Mood.Sleepy,Mood.Playful");
    promise("the wish of the choice", stageChoice, write(stageChoice.file, mood, pin(mood, 0), "Mood.Playful"), stageChoice.text.replace("= Mood.Sleepy", "= Mood.Playful"), "Lily jumps over Mint");
    promise("the wish of the loop", stageLoop, write(stageLoop.file, question, pin(question, 1), "5"), stageLoop.text.replace("jumps < 3", "jumps < 5"), `${[1, 2, 3, 4, 5].map((leaf) => `Hop! Leaf ${leaf}`).join("\n")}\nLily is across the pond`);
    promise("the wish of the calls", stageCalls, write(stageCalls.file, caught, pin(caught, "luck"), "jumps"), stageCalls.text.replace("caught(jumps, 3)", "caught(jumps, jumps)"), "Lily catches 16 flies");
    promise("a leaf that is too far", stageFiles, write(stageFiles.file, leaf, pin(leaf, 0), "5"), stageFiles.text.replace("var leaf = 2", "var leaf = 5"), "Splash!");
    gesture("the wish of the mistake", { ...stageMistake, checked: false }, write(stageMistake.file, feed, pin(feed, "flies"), "name"), stageMistake.text.replace("feed(name, count)", "feed(name, name)"));
    promised.push({ name: "the-wish-of-the-mistake", files: { [stageMistake.file]: stageMistake.text.replace("feed(name, count)", "feed(name, name)") }, entry: stageMistake.file, refused: "FLET1216" });
    // A box that is added goes after the last statement of the program, whatever that one holds.
    const last = stageChoice.graph.flow.at(-1).node;
    gesture("add at the end of the program", stageChoice, insert(stageChoice.file, stageChoice.text, spotOf(stageChoice.graph, last, "after"), `print("Good night")`), `${stageChoice.text.trimEnd()}\nprint("Good night")\n`);
}
{
    const one = { ...choice, files: careful(), entry: "dive.flet" }, at = open(one, "dive");
    gesture("one letter in a line with odd spaces", at, write(at.file, at.node("Set far"), pin(at.node("Set far"), 0), "power * 3"), at.text.replace("power * 2", "power * 3"));
    const back = at.node("Compare");
    gesture("a value made of parts gets brackets", at, write(at.file, back, pin(back, 0), "far == 2 || far"), at.text.replace("far > 6", "(far == 2 || far) > 6"), (at.checked = false));
}
{
    const text = `fun watch(heron: Int, awake: Bool) {\n    // the heron is close\n    if (heron < 5 && awake) {\n        print("Dive") // now\n    }\n    // what Lily does\n    // when she is safe\n    print("Sing")\n}\n\nwatch(3, true)\n`;
    const at = open({ files: { "watch.flet": text }, entry: "watch.flet", shows: "watch" });
    same("a condition in two parts", at.graph.nodes.map((node) => node.title).join(), "watch,Branch,Both / either,Compare,print,print");
    same("a comment is said by its node", at.node("Branch").comment, "the heron is close");
    gesture("a comment moves with its statement", at, move(at.file, text, at.node("print", 1), spotOf(at.graph, at.node("watch"), "next")),
        `fun watch(heron: Int, awake: Bool) {\n    // what Lily does\n    // when she is safe\n    print("Sing")\n    // the heron is close\n    if (heron < 5 && awake) {\n        print("Dive") // now\n    }\n}\n\nwatch(3, true)\n`);
    gesture("a way out that led nowhere", at, insert(at.file, text, spotOf(at.graph, at.node("Branch"), "no"), `print("Wait")`),
        text.replace(`        print("Dive") // now\n    }\n`, `        print("Dive") // now\n    } else {\n        print("Wait")\n    }\n`));
    gesture("after a statement with a comment on its line", at, insert(at.file, text, spotOf(at.graph, at.node("print", 0), "next"), `print("Splash")`), text.replace(`print("Dive") // now\n`, `print("Dive") // now\n        print("Splash")\n`));
    gesture("one is enough", at, sign(at.file, at.node("Both / either"), "||"), text.replace("&&", "||"));
    const wire = toolbox(at.project, at.file, at.graph, spotOf(at.graph, at.node("watch"), "next"), { variable: "awake", type: "Bool" });
    gesture("a wire let go in the empty", at, insert(at.file, text, spotOf(at.graph, at.node("watch"), "next"), wire.find((tool) => tool.title === "Branch").text), text.replace("{\n    // the heron", `{\n    if (awake) {\n        print("Yes")\n    }\n    // the heron`));
}
{
    const at = open(choice), match = at.node("Match"), spot = spotOf(at.graph, match, "case0");
    gesture("a first statement in a case", at, insert(at.file, at.text, spot, `print("Yum")`), at.text.replace(`print("Lily catches a fly")`, `print("Yum")\n            print("Lily catches a fly")`));
    gesture("an empty case", at, remove(at.file, at.text, at.node("print", 0)), at.text.replace(`            print("Lily catches a fly")\n`, ""));
}

// ---- 4. The run of each program of the stage, step by step, as the page shows it before its compiler is there: the way
// through the graph, and what is printed.
const kept = path.join(site, "tadpole", "runs.js"), written = process.argv.includes("--write");
if (!written) {
    const { RUNS } = await import("../tadpole/runs.js");
    for (const one of examples(say)) {
        const project = readProject(one.files), { places } = marked(project), steps = stepsOf(RUNS[one.id].map((step) => (typeof step === "string" ? step : MARK + step.join(" "))), places);
        const graphs = [nameNodes(graphOf(project, one.entry, null))], { moves, path: seen } = walk(steps, graphs);
        same(`${one.id}: what its run prints`, steps.filter((step) => step.kind === "print").map((step) => step.print).join("\n"), one.prints.join("\n"));
        const title = (node) => node.title || node.code, told = moves.map((move, i) => ({ go: () => title(move.node), call: () => `(${move.to.code}`, back: () => ")", asks: () => (move.node === moves[i - 1]?.node ? "" : `?${move.node.code}`), print: () => `"${move.line}"`, worth: () => `${move.node.outputs.find((pin) => pin.id === move.pin).name}=${move.text}` })[move.kind]()).filter(Boolean).join(" ");
        same(`${one.id}: its way`, told, {
            choice: `Set mood mood=Sleepy Match print "Lily naps on a leaf"`,
            loop: `Set jumps jumps=0 While ${[1, 2, 3].map((jump) => `Set jumps jumps=${jump} print "Hop! Leaf ${jump}"`).join(" ")} print "Lily is across the pond"`,
            calls: `Set jumps jumps=4 Set flies ?caught flies=12 print "Lily catches 12 flies"`,
            files: `Set leaf leaf=2 Branch ?canReach print "Lily lands on leaf 2"`,
            mistake: `Set name name=Mint Set count count=2 ${say.feedFrog} "Mint eats 2 flies"`,
        }[one.id]);
        const wires = graphs[0].wires.filter((wire) => wire.kind !== "value");
        same(`${one.id}: the wires that nobody took`, wires.filter((wire) => !seen.wires.has(wire.id)).map((wire) => wire.from.exits.find((exit) => exit.id === wire.out).name).join(), { choice: "Mood.Hungry,Mood.Playful", files: "no" }[one.id] ?? "");
    }
}

// ---- 5. frog has the last word.
if (frog) {
    const place = fs.mkdtempSync(path.join(os.tmpdir(), "tadpole-check-"));
    const runs = (name, files, entry, what) => {
        const folder = path.join(place, name);
        fs.mkdirSync(folder, { recursive: true });
        for (const [file, text] of Object.entries(files)) fs.writeFileSync(path.join(folder, file), text);
        return spawnSync(frog, [what, entry], { cwd: folder, encoding: "utf8", timeout: 600_000 });
    };
    if (written) {
        const all = {};
        for (const one of examples(say)) {
            const { files } = marked(readProject(one.files)), said = runs(`run-${one.id}`, files, one.entry, "run");
            if (said.status !== 0) { console.error(said.stdout + said.stderr); process.exit(1); }
            all[one.id] = said.stdout.trimEnd().split("\n").map((line) => { const [whole, number, worth] = new RegExp(`^${MARK}(\\d+)(?: (.*))?$`, "u").exec(line) ?? []; return whole === undefined ? line : worth === undefined ? [+number] : [+number, worth]; });
        }
        fs.writeFileSync(kept, `// How the programs of the stage run, step by step, as frog ran them: a line that is printed, or the number of a mark (walk.js)
// with what a variable is worth. Site/tools/tadpole-check.mjs --frog <path> --write writes this file.
export const RUNS = {
${Object.entries(all).map(([id, steps]) => `    ${id}: ${JSON.stringify(steps)},`).join("\n")}
};
`);
        console.log(`Written: ${kept}`);
    } else {
        for (const one of programs) {
            const said = runs(one.name, one.files, one.entry, "check");
            same(`frog check ${one.name}`, said.status === 0 ? "ok" : `${said.stdout}${said.stderr}\n${Object.values(one.files).join("\n")}`, "ok");
        }
        for (const one of examples(say)) same(`frog run ${one.id}`, runs(`plain-${one.id}`, one.files, one.entry, "run").stdout.trim(), one.prints.join("\n"));
        for (const one of promised) {
            const said = runs(`promised-${one.name}`, one.files, one.entry, one.refused ? "check" : "run");
            if (one.refused) same(`${one.name}: refused`, said.status !== 0 && `${said.stdout}${said.stderr}`.includes(one.refused), true); else same(`${one.name}: what it prints`, said.stdout.trim(), one.prints);
        }
    }
    fs.rmSync(place, { recursive: true, force: true });
}

if (wrong.length > 0) { console.error(wrong.join("\n")); console.error(`\n${wrong.length} wrong, of ${done}`); process.exit(1); }
console.log(`Tadpole's page: ${done} checks, all right${frog ? `; frog accepts ${programs.length} programs` : ""} (${languages.join(", ")})`);
