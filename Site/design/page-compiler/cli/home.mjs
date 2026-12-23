// Puts the folder an installer lays out at ~/.frog/ai (the rules, the lookup pack, the starters: what `frog doc`, `frog
// example`, `frog brief` and `frog new --template` read) into one file, which the page asks for when a command needs it:
//   node cli/home.mjs <ai folder> <out.json>
import { readFileSync, readdirSync, writeFileSync } from "node:fs";
import path from "node:path";
const [folder, out] = process.argv.slice(2), files = {};
const walk = (at) => { for (const e of readdirSync(path.join(folder, at), { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1))) if (e.isDirectory()) walk(path.join(at, e.name)); else files["/home/you/.frog/ai/" + path.join(at, e.name)] = readFileSync(path.join(folder, at, e.name), "utf8"); };
walk("");
writeFileSync(out, JSON.stringify(files));
console.log(`${Object.keys(files).length} files, ${JSON.stringify(files).length} characters`);
