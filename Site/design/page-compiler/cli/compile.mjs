// Compiles the frog command line, fitted to a page (overlay.mjs), with the page compiler itself, under Node:
//   node --stack-size=8000 cli/compile.mjs <translated page compiler .mjs> <sources folder> <out module .json>
import { readFileSync, readdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
const [compiler, folder, out] = process.argv.slice(2);
const { call } = await import(pathToFileURL(path.resolve(compiler)).href);
const files = (at) => readdirSync(path.join(folder, at), { withFileTypes: true }).flatMap((e) => e.isDirectory() ? (["tests", "data", "probes", "kernels"].includes(e.name) ? [] : files(path.join(at, e.name))) : /\.(flet|pad)$/.test(e.name) ? [path.join(at, e.name)] : []);
const cpu = () => { const u = process.cpuUsage(); return (u.user + u.system) / 1000; };
const t = cpu();
if (!process.env.PAGE) call("pageSystem", "linux"); // PAGE=1: a program for a page, the page compiler itself for one
call("pageKeepBodies", false);
let bytes = 0;
for (const f of files("")) { const text = readFileSync(path.join(folder, f), "utf8"); bytes += text.length; call("pageAddFile", "/" + f, text); }
const said = call("pageCompile", "/main.flet");
if (process.env.RAW) writeFileSync(process.env.RAW, said);
const answer = JSON.parse(said);
const errors = answer.diagnostics.filter((d) => d.severity === "error");
for (const d of errors.slice(0, 20)) console.log(`error ${d.code}: ${d.message}\n  --> ${d.file.slice(1)}:${d.line}:${d.column}${d.help ? "\n  help: " + d.help : ""}`);
if (!answer.module) { console.log(`${errors.length} errors`); process.exit(1); }
writeFileSync(out, JSON.stringify(answer.module));
console.log(`compiled ${bytes} characters of Froglet in ${((cpu() - t) / 1000).toFixed(1)} s of processor time: ${answer.module.funcs.length} functions, ${answer.module.code.length / 3} instructions; host functions: ${Object.values(answer.module.natives).filter((n) => !/^std\.(str|typeOf|print|Int|Float|min|max|clamp|now|toUtf8|fromUtf8|String|len|range|assert|panic)$/.test(n)).join(" ")}`);
