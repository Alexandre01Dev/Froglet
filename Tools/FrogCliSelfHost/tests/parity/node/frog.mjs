// The frog of a tree on Node, made by build.sh: `node --stack-size=60000 frog.mjs <command> <arguments>`. It does what a
// native frog does, more slowly, but for what needs threads or a program's machine code while it runs; `build --native`
// writes the program's LLVM units and starts clang as a native frog does (FROGPATH must then name any file).
//
import fs from "node:fs"; import path from "node:path"; import { spawnSync } from "node:child_process"; import { fileURLToPath, pathToFileURL } from "node:url";
const here = path.dirname(fileURLToPath(import.meta.url));
let args = process.argv.slice(2);
class Node { setAttribute() {} getAttribute() { return null; } addEventListener() {} }
class Element extends Node { tagName = "BODY"; } class Text extends Node {} class DocumentFragment extends Node {} class Event {}
class Document extends Node { documentElement = new Element(); body = this.documentElement; }
Object.assign(globalThis, { Node, Element, Text, DocumentFragment, Event, Document, document: new Document(), window: globalThis, addEventListener() {}, matchMedia: () => ({ matches: false, addEventListener() {} }) });
// --serve <jobs> <results> [seconds]: one JSON a line, {id, cwd, args}; answers {id, exit, stdout, stderr, seconds}. It
// starts no job past the seconds, and none whose answer <results> already has.
let serving = args[0] == "--serve", jobs = [], job = null, out = "", err = "", jobCode = 0, began = 0, first = true;
const stopAt = Date.now() + 1000 * Number(serving && args[3] || 1e9), results = serving ? args[2] : null, say = t => { err += t + "\n"; };
if (serving) {
  const known = new Set(fs.existsSync(results) ? fs.readFileSync(results, "utf8").split("\n").filter(Boolean).map(l => JSON.parse(l).id) : []);
  jobs = fs.readFileSync(args[1], "utf8").split("\n").filter(Boolean).map(l => JSON.parse(l)).filter(j => !known.has(j.id));
  console.log = (...a) => { out += a.join(" ") + "\n"; };
}
const nextJob = () => {
  if (!serving) { const f = first; first = false; return f ? "1" : "0"; }
  if (job) fs.appendFileSync(results, JSON.stringify({ id: job.id, exit: jobCode, stdout: out, stderr: err, seconds: (Date.now() - began) / 1000 }) + "\n");
  job = Date.now() > stopAt ? null : jobs.shift(); if (!job) return "0";
  out = err = ""; jobCode = 0; began = Date.now(); process.chdir(job.cwd); process.env.PWD = job.cwd; args = job.args; return "1";
};
const fail = (c, m) => { const e = new Error(c + ": " + m); e.code = c; throw e; };
const io = f => { try { return f(); } catch (e) { if (/^FLET/.test(e.code || "")) throw e; fail("FLET3401", e.message); } };
globalThis.$bridge = text => {
  const i = text.indexOf("\n"), verb = i < 0 ? text : text.slice(0, i), rest = i < 0 ? "" : text.slice(i + 1), j = rest.indexOf("\n"), a = j < 0 ? rest : rest.slice(0, j), b = j < 0 ? "" : rest.slice(j + 1);
  switch (verb) {
    case "next": return nextJob();
    case "args": return args.slice();
    case "crash": jobCode = "crash"; if (serving) say("crash: " + rest); else { console.error("crash: " + rest); process.exitCode = 70; } return "";
    case "readText": return io(() => { const t = fs.readFileSync(a, "utf8"); return t.charCodeAt(0) == 65279 ? t.slice(1) : t; });
    case "writeText": return io(() => { fs.writeFileSync(a, b); return ""; });
    case "exists": return fs.existsSync(a) ? "1" : "0";
    case "list": return io(() => fs.readdirSync(a).sort());
    case "readBytes": return io(() => Array.from(fs.readFileSync(a)));
    case "writeBytes": return io(() => { fs.writeFileSync(a, Buffer.from(b == "" ? [] : b.split(",").map(Number))); return ""; });
    case "createFolder": return io(() => { fs.mkdirSync(a, { recursive: true }); return ""; });
    case "env": return process.env[a] ?? null;
    case "platform": return process.env.PLATFORM || { darwin: "macos", win32: "windows" }[process.platform] || "linux";
    case "run": case "output": { const r = spawnSync(a, b == "" ? [] : b.split("\n"), { stdio: verb == "run" ? "inherit" : ["ignore", "pipe", "inherit"], encoding: "utf8" });
      if (r.error) fail("FLET3401", r.error.message); return verb == "run" ? r.status ?? 1 : r.stdout; }
    case "eprint": if (serving) err += rest + "\n"; else fs.writeSync(2, rest + "\n"); return "";
    case "writeOut": if (serving) out += rest; else fs.writeSync(1, rest); return "";
    case "readLine": case "readAll": return verb == "readAll" ? fs.readFileSync(0, "utf8") : null;
    case "exit": jobCode = Number(a); if (!serving) process.exitCode = jobCode; return "";
    default: fail("FLET3401", "bridge: " + verb);
  }
};
await import(pathToFileURL(path.join(process.env.FROG_NODE || here, "out", "frogjs.js")).href);
