// The real compiler of Froglet, in the page: it says what is wrong in a program, and it runs the program. Nobody downloads it
// for a page they only read: it comes when the page is idle on a good line, or with the first gesture.
import { readProject } from "./graph.js";
import { marked, stepsOf } from "./walk.js";

const place = document.querySelector("script[data-froglet]")?.dataset;
const address = (folder, name) => new URL(folder + name, document.baseURI).href;
let page = null, coming = null;
export const ready = () => page !== null;
export function load() {
    coming ??= import(address(place.froglet, "froglet-page.js")).then(async (module) => { await module.charge(); return (page = module); }).catch((error) => { coming = null; throw error; });
    return coming;
}
/** A script of the home page: its frog, and the list of what can be written at the caret. */
export const fromHome = (name) => import(address(place.home, name));

const codes = () => (codes.known ??= fetch(new URL(place.codes, document.baseURI)).then((answer) => answer.json()).catch(() => ({})));
/** The address of the page of an error code, or "". */
export async function pageOf(code) { const to = (await codes())[code]; return to ? new URL(`${place.root}${document.documentElement.lang}/${to}.html#${code}`, document.baseURI).href : ""; }

/** What the compiler says of a program: { ok, module, problems }, or null when a newer question took its place. */
export async function check(files, entry) {
    const compiler = await load(), answer = await compiler.compile(files, { entry });
    return answer.cancelled ? null : { ok: answer.ok, module: answer.module, problems: answer.problems.filter((one) => one.severity !== "warning") };
}
export const ask = async (what, files, file, at) => (await load()).ask(what, files, file, at);

/** Runs a program that was compiled: { lines, problem }. */
export async function run(module) {
    const compiler = await load(), lines = [], box = document.createElement("div");
    let problem = null;
    box.hidden = true;
    document.body.append(box);
    const result = compiler.run(module, box, { limit: 300, onPrint: (line) => { if (lines.length < 4000) lines.push(String(line)); }, onProblem: (one) => (problem ??= one) });
    await new Promise((done) => setTimeout(done, 0));
    result.stop?.();
    box.remove();
    return { lines, problem: problem ?? (result.ok ? null : result.problems[0]) };
}

/** The way a program really takes (walk.js): the steps of the same program with its marks, or null when it does not run. */
export async function follow(files, entry) {
    const { files: written, places } = marked(readProject(files)), compiler = await load(), answer = await compiler.compile(written, { entry });
    if (answer.cancelled || !answer.ok) return null;
    const { lines, problem } = await run(answer.module);
    return { steps: stepsOf(lines, places), problem };
}
