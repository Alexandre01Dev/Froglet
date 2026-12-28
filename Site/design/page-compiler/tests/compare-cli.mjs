// The command line of the page beside the native frog, on the same files: what each writes, and its exit code.
//
//   node --stack-size=4000 tests/compare-cli.mjs <folder with frog-worker.js> <native frog> <work folder> [--home <file.json>] [--ai <folder>] [--env NAME=value]...
//
// The native frog runs in <work folder>/pond, the page's in /pond; that folder's name is written /pond in both texts, and
// times are written "N ms". Prints each command, "the same" or both texts, and the page's processor time, first and second.
import { mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { spawnSync } from "node:child_process";
import path from "node:path";
import { pathToFileURL } from "node:url";
const [dist, native, work, ...rest] = process.argv.slice(2), options = { env: {} };
for (let i = 0; i < rest.length; i += 2) if (rest[i] === "--env") { const [k, ...v] = rest[i + 1].split("="); options.env[k] = v.join("="); } else options[rest[i].slice(2)] = rest[i + 1];
const files = {
  "main.flet": 'for (name in ["Kero", "Lily", "Moss"]) {\n    print("Hello ${name}")\n}\n',
  "wrong.flet": 'const names = ["Kero", "Lily"]\nInt count = names\nprint(coutn)\n',
  "habits.flet": 'let pond = ["Kero", "Lily"];\npond.push("Moss");\nconsole.log(pond);\n',
  "fails.flet": 'print("before")\nList<Int> xs = [1]\nprint(xs[3])\n',
  "greet.flet": 'export fun greet(name: String): String {\n    return "Hello ${name}";\n}\n',
  "greet_test.flet": 'import greet.{greet}\n\nfun testGreets() {\n    assert(greet("Kero") == "Hello Kero")\n}\n\nfun testNoName() {\n    print("trying nobody")\n    assert(greet("") == "Hello", "an empty name leaves a space")\n}\n',
  "screen.fletx": 'include std.dom;\n\nstate count = 0;\n\nexport fun App(): Node {\n    return <button onClick={fun(e: Event) { count += 1; }}>{count}</button>;\n}\n',
};
const commands = [["--help"], ["version"], ["check", "main.flet"], ["check", "wrong.flet"], ["check", "--no-fix", "habits.flet"], ["fix", "--dry-run", "habits.flet"], ["check", "habits.flet"], ["fix", "habits.flet"], ["run", "main.flet"], ["run", "fails.flet"], ["run", "wrong.flet"], ["test", "greet_test.flet"], ["explain", "FLET1204"], ["explain", "FLET1216"], ["brief"], ["doc", "std.json"], ["doc", "List"], ["example", "sort"], ["build", "--target", "web", "screen.fletx"], ["build", "--target", "web", "main.flet", "-o", "out"], ["new", "garden"], ["check", "garden"], ["run", "garden"], ["new", "shop", "--ui"], ["nope"]];
const pond = path.join(work, "pond"), home = path.join(work, "home");
rmSync(work, { recursive: true, force: true }); mkdirSync(pond, { recursive: true }); mkdirSync(home, { recursive: true });
for (const f in files) writeFileSync(path.join(pond, f), files[f]);
const laid = Object.fromEntries(Object.entries(files).map(([f, t]) => ["/pond/" + f, t]));
// The Worker fetches frog-home.json at the first command that reads it; Node's fetch does not read files.
globalThis.fetch = async (url) => ({ json: async () => JSON.parse(readFileSync(options.home ?? url, "utf8")) });
let heard = () => {}; globalThis.self = { postMessage: (m) => heard(m) };
await import(pathToFileURL(path.resolve(dist, "frog-worker.js")).href);
self.onmessage({ data: { files: laid, cwd: "/pond", env: {} } });
const cpu = () => { const u = process.cpuUsage(); return (u.user + u.system) / 1000; };
let id = 0;
const page = async (args) => { let out = "", code = null; heard = (m) => { if (m.text !== undefined) out += m.text; else if (m.code !== undefined) code = m.code; }; const t = cpu(); self.onmessage({ data: { id: ++id, args, cwd: "/pond" } }); for (let i = 0; code === null && i < 5000; i++) await new Promise((r) => setTimeout(r, 1)); return { out, code, ms: Math.round(cpu() - t) }; };
const tidy = (t) => t.replaceAll(pond, "/pond").replaceAll(home, "/home/you").replace(/\b\d+(\.\d+)? (ms|s)\b/g, "N ms").replace(/\r/g, "").trimEnd();
let same = 0;
for (const args of commands) {
  const n = spawnSync("/bin/sh", ["-c", 'exec "$0" "$@" 2>&1', native, ...args], { cwd: pond, encoding: "utf8", env: { PATH: process.env.PATH, HOME: home, USERPROFILE: home, PWD: pond, FROG_NO_CACHE: "1", ...(options.ai ? { FROG_AI_HOME: options.ai } : {}), ...options.env } });
  const one = await page(args), a = tidy(n.stdout), b = tidy(one.out), equal = a === b && n.status === one.code;
  if (equal) same++;
  console.log(`\n$ frog ${args.join(" ")}\n  ${equal ? "the same" : "DIFFERENT"} (code ${one.code}${n.status === one.code ? "" : `, native ${n.status}`}; ${b.split("\n").length} lines; page ${one.ms} ms)`);
  if (!equal) { const x = a.split("\n"), y = b.split("\n"); let i = 0; while (i < x.length && x[i] === y[i]) i++; console.log(`  from line ${i + 1}:\n    native: ${x.slice(i, i + 5).join("\n            ")}\n    page:   ${y.slice(i, i + 5).join("\n            ")}`); }
}
console.log(`\n${same} of ${commands.length} commands the same`);
