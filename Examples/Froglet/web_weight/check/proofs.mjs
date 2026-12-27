// proofs.mjs <runtime.mjs> <work folder of the check> <scratch folder> [<word of a proof>...]: does the check notice a wrong proof?
//
// The direct form of a page (../lab) leaves out a check when it proves that the check cannot fail. Each line below makes one proof
// always succeed, writes every page of the check again with that lie, and runs the check: the programs that noticed are printed.
// A proof whose lie no program notices is a hole in the check, unless the reason beside it says why none can. About six
// seconds a line. The pages are written for a host that calls only what the program exports: more is proved there. Exit 1 when there is a hole, or when a text looked for is no longer in the lab.
import { spawnSync } from "node:child_process";
import { cpSync, mkdirSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const HERE = path.dirname(fileURLToPath(import.meta.url)), [runtime, pagesPath, scratchPath, ...only] = process.argv.slice(2);
if (!scratchPath) { console.error("usage: node proofs.mjs <runtime.mjs> <work folder of the check> <scratch folder> [<word of a proof>...]"); process.exit(2); }
const pages = path.resolve(pagesPath), scratch = path.resolve(scratchPath), lab = path.join(scratch, "lab"), out = path.join(scratch, "pages");

// [what is taken for sure, the file, the text looked for, what stands there instead, why no program can show it]
const PROOFS = [
    ["nothing", "flow.mjs", "", ""],
    ["nothing changes what a loop goes through", "effects.mjs", "let safe = !hits(e, places);", "let safe = true;"],
    ["a loop's calls change nothing", "effects.mjs", "for (const c of [...e.calls]) { const g = own.get(P.funcs[c]); for (const k of", "for (const c of []) { const g = own.get(P.funcs[c]); for (const k of"],
    ["a queue taken out of its variable is held by nothing else", "effects.mjs", "if (F.held(own1, `g${stored}`)) return null;", ""],
    ["a queue's variable only ever gets new lists", "effects.mjs", "!freshStore(g, j)", "false"],
    ["no loop asks whether a collection changed", "effects.mjs", "P.versioned = (v) => {", "P.versioned = (v) => { return false;"],
    ["a key once seen stays", "effects.mjs", "if (e.any || e.store.has(a) || e.store.has(b) || a === lost || b === lost || (kind", "if (false && (kind"],
    ["a key stays whatever is called", "effects.mjs", "if (e.calls.size) for (const q of [...e.calls])", "if (e.calls.size) for (const q of [])"],
    ["a key's variable stays the same", "effects.mjs", "a === lost || b === lost ||", ""],
    ["a Map's variable stays the same", "effects.mjs", "e.store.has(a) || e.store.has(b) ||", ""],
    ["a place that indexOf gave is there", "effects.mjs", '(kind !== "i" || IN[i].has(`n|${k}`))', "true"],
    ["a list never gets shorter", "effects.mjs", "(whole.shrink.has(p) ? 0 : F.least(p.slice(1)))", "9"],
    ["every Int is small", "flow.mjs", "const sizeOf = (v) => {", "const sizeOf = (v) => { return 0;"],
    ["what is added to a small Int is 1", "flow.mjs", "if (Math.abs(by) === 1 || by === 0) return n === 0 &&", "if (true) return n === 0 &&"],
    ["no Int is below 0", "js.mjs", 'return a === 0 ? e : js(12, 0, [e, 12], "+0"); }', "return e; }"],
    ["a variable is declared before anything reads it", "flow.mjs", "if (reads.has(x.a)) { P.early.add(x.a); learn(`g${x.a}`, NULL); } stored", "stored"],
    ["what is given by reference stays the same", "flow.mjs", "toRef(v, TOP); return TOP;", "return TOP;"],
    ["nobody reads a function's result", "flow.mjs", "f.unused = !used.has(f.index);", "f.unused = true;"],
    ["a function that gives back its parameter does not set it", "js.mjs", '&& !c.some((x) => (x.o === "StoreLocal" || x.o === "CreateLocalReference") && x.a === p)', ""],
    ["every argument is of its type", "js.mjs", "const sure = (i, p) =>", "const sure = () => true, sure1 = (i, p) =>"],
    ["every result is of its type", "js.mjs", "const fits = (t, want) =>", "const fits = (t, want) => true ||"],
    ["every value stored in a field is of its type", "js.mjs", "if (t === null || (flow && value !== undefined && !flow.canFail(value, t)))", "if (true)"],
    ["every object is of the class whose field is read", "js.mjs", "has: (v, b) => {", "has: (v, b) => { return true;", "the compiler refuses the access, or a check of the type stands before it"],
    ["every record is the one whose field is read", "js.mjs", "mine: (e, r, v) => {", "mine: (e, r, v) => { return e;", "the compiler refuses the access, or a check of the type stands before it"],
    ["every element is one that holds no script", "flow.mjs", '(atoms[i].x.includes("!") || atoms[i].x === "Text")', "true"],
    ["every template holds no script", "templates.mjs", "if (all.some((t) => REFUSED.test(t[0]))) continue;", ""],
    ["every attribute's name is a safe one", "js.mjs", "const SAFE = (n) =>", "const SAFE = (n) => true ||"],
    ["an element always has a parent", "js.mjs", '_rw: \'(e,n)=>{e.parentNode||$E("FLET3304","The element has no parent.");e.replaceWith(n)}\'', "_rw: '(e,n)=>{e.replaceWith(n)}'"],
    ["timers are few", "js.mjs", '_n>4095&&$E("FLET3306","More than 4096 timers at once.");', ""],
    ["no timer is ever stopped", "js.mjs", 'return M.natives[x.a].startsWith("std.dom.set") && !!a?.length', "return true || !!a?.length"],
    ["a listener is never given twice", "js.mjs", "if (tidyUp.fresh(P, written) && !", "if (!"],
    ["nothing catches an error", "js.mjs", "const plainErrors = !!flow &&", "const plainErrors = !!flow || !!flow &&"],
    ["every text shown is short", "js.mjs", "const cutText = (e, d = 0) => (", "const cutText = (e, d = 0) => (true || "],
    ["every collection is empty", "flow.mjs", "empty: (v) =>", "empty: (v) => true ||"],
    ["a turn of a loop needs no variable of its own", "passes.mjs", '? last[i] >= 0 :', "? false :"],
    ["a condition that is not known holds", "flow.mjs", "return yes === no ? undefined : yes;", "return yes;"],
    ["what a parameter nobody reads is given does nothing", "inline.mjs", "e.a[p] && e.a[p].c < 3", "e.a[p]"],
    ["every function called has that many parameters", "js.mjs", "to.every((F) => F && F.params === args.length)", "to.every((F) => F)"],
    ["no listener hears of the focus", "effects.mjs", "blur = true;", "", "the small DOM tells nobody of the focus: that a browser may do so when an element goes is only taken into account"],
];

let holes = 0;
rmSync(scratch, { recursive: true, force: true }); mkdirSync(scratch, { recursive: true });
symlinkSync(HERE, path.join(scratch, "check")); // the lab reads the list of the programs
for (const [name, file, from, to, why] of PROOFS) {
    if (only.length && !only.some((w) => name.includes(w))) continue;
    rmSync(lab, { recursive: true, force: true }); cpSync(path.join(HERE, "../lab"), lab, { recursive: true });
    const text = readFileSync(path.join(lab, file), "utf8");
    if (from && !text.includes(from)) { holes++; console.log(`GONE   ${name}: this text is no longer in ${file}`); continue; }
    writeFileSync(path.join(lab, file), text.replace(from, () => to));
    const made = spawnSync(process.execPath, ["--expose-internals", path.join(lab, "apply.mjs"), path.resolve(runtime), pages, out], { encoding: "utf8", maxBuffer: 1 << 28, env: { ...process.env, CALLS: "exports" } });
    const refused = made.stdout.split("\n").filter((l) => l.trim() && !l.includes(" -> ")).map((l) => l.split(" ")[0]);
    const { stdout } = spawnSync(process.execPath, [path.join(HERE, "check.mjs"), "-", out, "--run-only"], { encoding: "utf8", maxBuffer: 1 << 28 });
    const failed = [...stdout.matchAll(/^FAIL ([\w-]+)/gm)].map((m) => m[1]).filter((n) => !refused.includes(n));
    const verdict = name === "nothing" ? (failed.length || refused.length ? "BROKEN" : "ok    ") : failed.length ? "seen  " : why ? "never " : "UNSEEN";
    if (verdict === "BROKEN" || verdict === "UNSEEN") holes++;
    console.log(`${verdict} ${name}${failed.length ? `: ${failed.length} (${failed.slice(0, 6).join(" ")}${failed.length > 6 ? " …" : ""})` : why ? `: ${why}` : ""}${refused.length ? `  [not written: ${refused.join(" ")}]` : ""}`);
}
console.log(holes ? `${holes} to look at` : "every wrong proof is noticed");
process.exit(holes ? 1 : 0);
