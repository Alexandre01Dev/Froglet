// The frog command line of the page, driven under Node: the Worker's own code, with a stand-in for the Worker's two ends.
//
//   node --stack-size=4000 tests/cli.mjs <folder with frog-worker.js> [--dir <folder of files>] [--at /pond] [--home <file.json>] -- <command> [-- <command>]...
//
// Use --args to pass a literal -- through to a program.
// Each command is written as in a terminal, without the word frog. A command may be followed by lines to type: <<line.
import { readFileSync, readdirSync } from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
const words = process.argv.slice(2), dist = words.shift(), options = { at: "/pond" };
while (words[0] !== "--") { options[words.shift().slice(2)] = words.shift(); }
const commands = []; for (const w of words) if (w === "--") commands.push([]); else commands[commands.length - 1].push(w === "--args" ? "--" : w);
const files = {};
const walk = (at) => { for (const e of readdirSync(path.join(options.dir, at), { withFileTypes: true })) if (e.isDirectory()) walk(path.join(at, e.name)); else files[options.at + "/" + path.join(at, e.name)] = readFileSync(path.join(options.dir, at, e.name), "utf8"); };
if (options.dir) walk("");
// The Worker fetches frog-home.json beside it; Node's fetch does not read files.
globalThis.fetch = async (url) => ({ json: async () => JSON.parse(readFileSync(options.home ?? url, "utf8")) });
const cpu = () => { const u = process.cpuUsage(); return (u.user + u.system) / 1000; };
let heard = () => {};
globalThis.self = { postMessage: (m) => heard(m) };
const start = cpu();
await import(pathToFileURL(path.resolve(dist, "frog-worker.js")).href);
self.onmessage({ data: { files, cwd: options.at, env: {} } });
console.log(`(loaded in ${Math.round(cpu() - start)} ms of processor time)`);
let id = 0;
for (const command of commands) {
  const args = command.filter((w) => !w.startsWith("<<")), lines = command.filter((w) => w.startsWith("<<")).map((w) => w.slice(2)), typed = [];
  const changed = {}; let code = null, waits = null, out = "";
  heard = (m) => { if (m.text !== undefined) { out += m.text; process.stdout.write(m.text); } else if (m.file !== undefined) changed[m.file] = m.content; else if (m.code !== undefined) code = m.code; else if (m.waits) waits = m.written; };
  console.log(`\n$ frog ${args.join(" ")}`);
  const t = cpu(); id++;
  const answered = async () => { while (code === null && waits === null) await new Promise((r) => setTimeout(r, 1)); };
  self.onmessage({ data: { id, args, cwd: options.at } });
  await answered();
  while (code === null && waits !== null) { const written = waits; waits = null; typed.push(lines.length ? lines.shift() : null); self.onmessage({ data: { id, args, cwd: options.at, typed: [...typed], written, again: true } }); }
  console.log(`(code ${code}, ${Math.round(cpu() - t)} ms; files: ${Object.entries(changed).map(([f, c]) => f + (c === null ? " gone" : "")).filter((f) => !f.startsWith("/home/")).join(" ") || "none"})`);
}
