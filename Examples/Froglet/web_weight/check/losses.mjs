// losses.mjs <frog> <work folder>: does the check notice a loss? Each line below takes one thing away from the page's machine,
// the check runs on every page with that machine, and the programs that noticed are printed.
//
// The pages are built whole (`--keep-all`): the machine is then the same text in all of them. A loss that no program can show
// has its reason beside it. For whoever changes the machine or the check; about five seconds a line. Exit 1 when a loss that
// a program could show is not noticed, or when a text looked for is no longer in the machine.
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const CHECK = path.join(path.dirname(fileURLToPath(import.meta.url)), "check.mjs"), [frog, workPath, ...only] = process.argv.slice(2);
if (!workPath) { console.error("usage: node losses.mjs <frog> <work folder> [<word of a loss>...]"); process.exit(2); }
const work = path.resolve(workPath);
const operation = (n, by) => [new RegExp(`\\ncase ${n}:.*`), `\ncase ${n}:${by}`]; // the numbers of OPS in froglet-vm.js

// [what is lost, the text looked for, what stands there instead, why no program can show it]
const LOSSES = [
    ["nothing", /^/, ""],
    ["CheckType checks nothing", ...operation(13, "break;")],
    ["a parameter's type is not checked", /if\(!t\.ok\(L\[i\]\)\)\$E\("FLET2005",`[^`]*`\);/, ""],
    ["a result's type is not checked", /if\(!t\.ok\(v\)\)\$E\("FLET2006",`[^`]*`\);/, ""],
    ["a Float parameter keeps an Int", 'if(t.f)L[i]=$fa(L[i],"Float")', ""],
    ["a Float result keeps an Int", 'return t.f?$fa(v,"Float"):v}', "return v}"],
    ["a change during an iteration is not seen where the count is asked", ...operation(47, "{const v=S.pop(),c=S.pop();S.push(c instanceof $Q?QF.n(c):$ic(c,$iv(c)));break}")],
    ["a change during an iteration is not seen where the value is taken", ...operation(48, "{const v=S.pop(),i=S.pop(),c=S.pop();S.push(c instanceof $Q?QF.s(c)[i]:$ii(c,i,$iv(c)));break}"), "the count is asked just before, and nothing runs in between"],
    ["a loop's closures share its variable", ...operation(65, "break;")],
    ["the same at module level", ...operation(66, "break;")],
    ["a struct is not copied", ...operation(15, "break;")],
    ["a struct read from a record is not copied", ...operation(72, "S.push(S.pop().v[a]);break;"), "a native program does not copy it either: apart.flet takes both answers"],
    ["a value that is no Bool in a condition", ...operation(32, "if(S.pop()!==true)ip=a;break;")],
    ["Not of what is no Bool", ...operation(23, "S.push(!S.pop());break;")],
    ["the stack is not cut at a catch", "S.length=h.sp;", "", "what is left lies under all that comes after"],
    ["LeaveTry forgets", ...operation(51, "break;")],
    ["LeaveCatch forgets", ...operation(52, "break;")],
    ["the runtime.error handlers are not told", "for(const h of M.errors||[])exec(h,[e],[])", ""],
    ["a cast's message says a for an", '"AEIOU".includes(n[0])?"an":"a"', '"a"'],
    ["a record's Float field keeps an Int", 'for(const i of d.fl)v[i]=$fa(v[i],"Float");', "", "the compiler has a CheckType Float before it"],
    ["a second completion is taken", 'if(f.r)$E("FLET2031"', 'if(0)$E("FLET2031"'],
    ["a Future is completed with any value", 'if(!(r instanceof $N)||r.d.n!="Result"||r.v.length!=1)', "if(0)", "the completer's parameter has the type Result, which is checked"],
    ["two names over what has no values", 'c instanceof Map?$iw(c,i,v):$E("FLET2503"', 'c instanceof Map?$iw(c,i,v):true?null:$E("FLET2503"'],
    ["a value left on the stack at every Pop", ...operation(57, "break;")],
    ["call answers null for undefined", "return i<0?undefined", "return i<0?null"],
    ["a listener is not removed", /removeEventListener\(/g, "addEventListener&&(()=>0)("],
    ["a timer cleared still rings", "clearTimeout(Number(id));clearInterval(Number(id))", ""],
    ["a slept Future cancelled still ends", "clearTimeout(o.t);SLEEPS--;o.t=0;return true", "return true"],
    ["trim leaves the end", 'case"trim":return ', 'case"trim":return o.trimStart?o.replace(/^\\s+/,""):'],
    ["a List resized keeps its version", "while(o.length<n)o.push(v);$V(o)", "while(o.length<n)o.push(v)"],
    ["texts are not made of texts", "createTextNode(", "createComment("],
    ["replaceWith keeps the old one", ".replaceWith(", ".after("],
    ["an unsafe address is accepted", "/^\\s*(javascript|vbscript):/i.test(v)", "false"],
    ["a style with a script's address is accepted", "/(javascript|vbscript):|expression\\s*\\(|-moz-binding|behavior\\s*:/i.test(v)", "false"],
    ["an Int past 2^53 is a rounded number", "return Number.isSafeInteger(t)?t+0:$B(BigInt(t))", "return t+0"],
    ["1/3 has a digit less", "const $fs=", "const $fs=v=>v===1/3?\"0.333333333333333\":$fs0(v),$fs0="],
];

execFileSync(process.execPath, [CHECK, frog, work, "--keep-all", "--build-only"], { stdio: "inherit" });
const pages = readdirSync(work).map((n) => path.join(work, n, "froglet-vm.js")).filter((f) => existsSync(f)), whole = readFileSync(pages[0], "utf8");
for (const p of pages) if (readFileSync(p, "utf8") !== whole) { console.error(`${p}: its machine is another text`); process.exit(1); }
let holes = 0;
try {
    for (const [name, from, to, why] of LOSSES) {
        if (only.length && name !== "nothing" && !only.some((w) => name.includes(w))) continue;
        const text = whole.replace(from, () => to);
        if (text === whole && name !== "nothing") { holes++; console.log(`GONE   ${name}: this text is no longer in the machine`); continue; }
        for (const p of pages) writeFileSync(p, text);
        const { stdout } = spawnSync(process.execPath, [CHECK, frog, work, "--run-only"], { encoding: "utf8", maxBuffer: 1 << 28 });
        const failed = [...stdout.matchAll(/^FAIL ([\w-]+)/gm)].map((m) => m[1]);
        const verdict = name === "nothing" ? (failed.length ? "BROKEN" : "ok    ") : failed.length ? "seen  " : why ? "never " : "UNSEEN";
        if (verdict === "BROKEN" || verdict === "UNSEEN") holes++;
        console.log(`${verdict} ${name}${failed.length ? `: ${failed.length} (${failed.slice(0, 6).join(" ")}${failed.length > 6 ? " …" : ""})` : why ? `: ${why}` : ""}`);
    }
} finally { for (const p of pages) writeFileSync(p, whole); }
console.log(holes ? `${holes} to look at` : "every loss a program can show is noticed");
process.exit(holes ? 1 : 0);
