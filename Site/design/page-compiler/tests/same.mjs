// Two builds of the page compiler, compared on every example: the whole answer, character for character, but the times.
//   node --stack-size=4000 tests/same.mjs <one> <other> <folder>...     a build is a .mjs with `call`, or <module.json>,<runtime.mjs>
// The answers come in the order the examples are given, each compiler keeping what it keeps between two programs.
import { existsSync, readFileSync, readdirSync } from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
const [one, other, ...roots] = process.argv.slice(2);
const url = (p) => pathToFileURL(path.resolve(p)).href;
const load = async (what) => { if (!what.includes(",")) return (await import(url(what))).call; const [module, runtime] = what.split(","); return (await import(url(runtime))).run(JSON.parse(readFileSync(module, "utf8"))).call; };
const calls = [await load(one), await load(other)];
const examples = (dir) => existsSync(path.join(dir, "example.json")) ? [dir] : readdirSync(dir, { withFileTypes: true }).filter((e) => e.isDirectory()).sort((a, b) => a.name < b.name ? -1 : 1).flatMap((e) => examples(path.join(dir, e.name)));
const files = (dir, at = "") => readdirSync(path.join(dir, at), { withFileTypes: true }).flatMap((e) => e.isDirectory() ? files(dir, path.join(at, e.name)) : [path.join(at, e.name)]).filter((f) => f != "example.json" && f != "expected.txt");
const cpu = () => { const u = process.cpuUsage(); return (u.user + u.system) / 1000; };
let same = 0, all = 0; const spent = [0, 0];
for (const folder of roots.flatMap(examples)) {
  const sources = files(folder), entry = ["main.flet", "main.fletx", "app.fletx"].find((f) => sources.includes(f)) ?? sources.find((f) => /\.fletx?$/.test(f));
  const answers = calls.map((call, x) => {
    const t = cpu();
    for (const f of sources) call("pageAddFile", "/" + f, readFileSync(path.join(folder, f), "utf8"));
    let answer; try { answer = call("pageCompile", "/" + entry).replace(/"times":\[[^]*$/, ""); } catch (e) { answer = "stopped: " + (e.message ?? e.v?.m ?? e); }
    for (const f of sources) call("pageRemoveFile", "/" + f);
    spent[x] += cpu() - t; return answer;
  });
  all++;
  if (answers[0] === answers[1]) same++;
  else { let i = 0; while (answers[0][i] === answers[1][i]) i++; console.log("DIFFERENT", folder.split("examples/")[1], "\n   one:  ", answers[0].slice(Math.max(0, i - 80), i + 160).replace(/\n/g, " "), "\n   other:", answers[1].slice(Math.max(0, i - 80), i + 160).replace(/\n/g, " ")); }
}
console.log(`${same} of ${all} answers are the same; processor time ${spent.map((s) => (s / 1000).toFixed(1) + " s").join(" and ")}`);
