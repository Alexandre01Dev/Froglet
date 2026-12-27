// Writes the page runtime (froglet-vm.js, whole) of a commit, as Tools/FrogCliSelfHost/web/generate.sh joins it:
// Froglet.Js/Web/froglet-lib.js, then Tools/FrogCliSelfHost/web/froglet-vm.js, without their comment lines.
//
//   node runtime.mjs <froglet-lib.js> <froglet-vm.js> <out.js> [--page]
//
// Without --page: the runtime as frog writes it, `run` exported. main's lacks what the compiler itself needs, and gets it
// here (claude/parite-frog-33e3df has it, and is written as it is):
//   - `Set` (CreateCollection 17), the one collection the compiler uses;
//   - an enum value without a payload as a key: the runtime makes one object of each ($ne), so a Map tells them apart; an
//     object whose class has no equals, too;
//   - a Worker has no document: `run` marks the page for CSS only where there is one.
//
// With --page: the same runtime for a program that a reader edits (froglet-page.js), as a function of its surroundings,
// `froglet(env)`, so that each run has its own state and what it is given for `document`, `console`, timers and the like:
//   - App goes into env.document's body, an element of the page;
//   - code that keeps the page for longer than env.limit milliseconds is stopped, and no catch of the program sees it
//     (every backward jump and every call counts); microtasks that follow each other are one stretch;
//   - an error knows the instruction it left the reader's own code at (env.at), and a failure in a listener or a timer goes
//     to env.fail.
import { readFileSync, writeFileSync } from "node:fs";
const [libPath, vmPath, outPath, mode] = process.argv.slice(2);
const bare = (path) => readFileSync(path, "utf8").split("\n").filter((l) => !l.startsWith("//")).join("\n");
let text = bare(libPath) + bare(vmPath);
const swap = (from, to) => {
  if (!text.includes(from)) throw new Error("runtime.mjs: not found: " + from.slice(0, 100));
  text = text.replace(from, () => to);
};
if (text.includes("\n{const r=document.documentElement;")) swap("\n{const r=document.documentElement;", '\nif(typeof document!="undefined"){const r=document.documentElement;');
if (!text.includes("case 75:")) {
  swap('const $K=k=>k!==null&&typeof k=="object"?', 'const $K=k=>k!==null&&typeof k=="object"&&!(k instanceof $N&&!k.v.length||k instanceof $O&&!k.c.s&&!k.c.m.equals)?');
  swap("const $iv=c=>Array.isArray(c)||c instanceof Map?", "const $iv=c=>Array.isArray(c)||c instanceof Map||c instanceof Set?");
  swap('$E("FLET3304",`The receiver of \'${n}\' is null.`);\n',
    '$E("FLET3304",`The receiver of \'${n}\' is null.`);\nelse if(o instanceof Set)switch(n){' +
    'case"length":return o.size;case"isEmpty":return o.size===0;case"contains":return o.has($K(a[0]));' +
    'case"add":{if(o.has($K(a[0])))return false;o.add(a[0]);$V(o);return true}case"remove":{const r=o.delete($K(a[0]));if(r)$V(o);return r}case"clear":return $mk(o)}\n');
  swap("default:$E(\"FLET3301\",`The operation", "case 75:if(a!=17)$E(\"FLET3301\",\"Of the collections, this page has List, Map and Set.\");S.push(new Set);break;\ndefault:$E(\"FLET3301\",`The operation");
}
if (mode === "--page") {
  swap('if(typeof document!="undefined"){const r=document.documentElement;r.setAttribute("data-platform","web");r.setAttribute("data-form-factor",$pf())}\n', "");
  swap("export function run(M){", `let IN=0,SPENT=0,END=0,TK=0,BEAT=false;
class $Stop{constructor(){this.code="FLET5001";this.message="FLET5001: The program kept the page busy for more than "+env.limit+" ms, so it was stopped. Is there a loop that never ends?"}}
const $tk=()=>{if(++TK&511)return;if(performance.now()>END)throw new $Stop};
function run(M){`);
  // What went wrong, as the program's catch would see it: its code and its message apart.
  swap("const $msg=v=>", "const $no0=x=>{const v=$te(x);env.fail(x,v&&v.e===1?v.m:$msg(v),v&&v.e===1?v.c:\"\")};\nconst $msg=v=>");
  // From the page into the program (the start, a listener, a timer, a microtask): a stretch of time, which ends when the
  // page has its turn again.
  swap("const exec=(fid,args,cs)=>frame(FN[fid],args,cs);", `const enter=(F,args,cs)=>{const t=performance.now();if(!BEAT){BEAT=true;SPENT=0;env.beat(()=>{BEAT=false})}
IN=1;END=t+env.limit-SPENT;try{return frame(F,args,cs)}finally{IN=0;SPENT+=performance.now()-t}};
const exec=(fid,args,cs)=>{if(!IN)return enter(FN[fid],args,cs);$tk();return frame(FN[fid],args,cs)};`);
  swap("case 31:ip=a;break;", "case 31:if(a<ip)$tk();ip=a;break;");
  swap("case 32:if(!$tb(S.pop()))ip=a;break;", "case 32:if(!$tb(S.pop())){if(a<ip)$tk();ip=a}break;");
  swap("catch(x){if(!H||!H.length)throw x;", "catch(x){if(x!==null&&typeof x==\"object\"&&!x.at){const p=env.at(ip-1,F.e);if(p)x.at=p}if(x instanceof $Stop||x&&x.uncaught||!H||!H.length)throw x;");
  // Newer VMs notify the program's error listeners before reporting the uncaught error.
  // Keep the notification inside the same time budget, including failures from the entry point.
  if (text.includes("const fail=x=>{const e=$te(x);")) {
    swap('const fail=x=>{const e=$te(x);try{for(const h of M.errors||[])exec(h,[e],[])}catch{}console.error("froglet: "+(e instanceof $O&&$is(e,"Error")?$S($mem(e,"code",[],true))+": "+$S($mem(e,"message",[],true)):$msg(e)));throw x};', 'const fail=x=>{const e=$te(x);if(!(x instanceof $Stop)){try{for(const h of M.errors||[])exec(h,[e],[])}catch{}}$no0(x)};');
    swap("try{frame({e:M.top", "try{enter({e:M.top");
  } else {
    swap("const fail=x=>{console.error(\"froglet: \"+$msg($te(x)));throw x};\ntry{frame({", "try{enter({");
  }
  const listeners = text.includes("const fail=x=>{const e=$te(x);");
  swap("[],[])}catch(x){fail(x)}\ntry{if(M.start>=0)exec(M.start,[],[]);else if(M.app>=0)$fl.append(document.body,exec(M.app,[],[]))}catch(x){fail(x)}",
    "[],[]);if(M.start>=0)exec(M.start,[],[]);else if(M.app>=0)$fl.append(document.body,exec(M.app,[],[]))}catch(x){" + (listeners ? "fail" : "$no0") + "(x)}");
  swap("const report=x=>console.error(x&&x.code?x.message:String(x));", "const report=x=>$no0(x);");
  swap('const $gc=(f,...a)=>{try{f(...a.slice(0,f.length))}catch(x){console.error("froglet: "+$msg($te(x)))}};', "const $gc=(f,...a)=>{try{f(...a.slice(0,f.length))}catch(x){$no0(x)}};");
  swap('const $wt=(g,r)=>queueMicrotask(()=>{try{g(r)}catch(x){console.error("froglet: "+$msg($te(x)));throw x}});', "const $wt=(g,r)=>queueMicrotask(()=>{try{g(r)}catch(x){$no0(x)}});");
  swap('console.error("froglet: FLET2032: "+m);const e=new Error(m);e.code="FLET2032";throw e', 'const e=new Error("FLET2032: "+m);e.code="FLET2032";e.at=f.r.v[0]?.at;env.fail(e,m,"FLET2032")');
  // A program of the terminal (cli/worker.js): the host functions it has besides a page's, and what runs after its top-level
  // code; env.end is given what that returned.
  swap("for(const t of[\"Document\",\"Element\",\"Window\"])", "if(env.natives)Object.assign(NATIVE,env.natives($E));\nfor(const t of[\"Document\",\"Element\",\"Window\"])");
  swap("[],[]);if(M.start>=0)", "[],[]);if(env.entry)env.end(env.entry(FN.map(f=>f.n),i=>exec(i,[],[])));else if(M.start>=0)");
  const given = ["document", "window", "console", "history", "location", "setTimeout", "setInterval", "clearTimeout", "clearInterval", "queueMicrotask",
    "requestAnimationFrame", "cancelAnimationFrame", "IntersectionObserver", "ResizeObserver", "MutationObserver"];
  text = `// The page runtime of Froglet, for a program that a reader edits. Written by runtime.mjs: do not edit.\nexport function froglet(env){\nconst {${given.join(",")}}=env;\n${text}\nreturn run}\n`;
}
writeFileSync(outPath, text);
