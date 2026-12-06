// Runs the WebAssembly build of frog-tracy-export (Tools/TracyExport, built with emscripten) on a capture under
// node, as a page would run it: the capture goes into the module's own file system, the converter is called, the
// JSON is read back. With a third argument, the output must equal that file (the native converter's export).
//
//   node scripts/tracy-export-wasm-check.mjs <frog-tracy-export.js> <capture.tracy> [<expected trace.json>]
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { resolve } from "node:path";

const [moduleFile, capture, expected] = process.argv.slice(2);
if (!moduleFile || !capture) {
  console.error("usage: node scripts/tracy-export-wasm-check.mjs <frog-tracy-export.js> <capture.tracy> [<expected trace.json>]");
  process.exit(2);
}
const createFrogTracyExport = createRequire(import.meta.url)(resolve(moduleFile));
const errors = [];
const module = await createFrogTracyExport({ printErr: line => errors.push(line) });
module.FS.writeFile("/capture.tracy", readFileSync(capture));
const code = module.callMain(["/capture.tracy", "/trace.json", "--max-events", "150000"]);
if (code !== 0) {
  console.error("FAIL: the converter answered " + code + ": " + errors[0]);
  process.exit(1);
}
const text = module.FS.readFile("/trace.json", { encoding: "utf8" });
const trace = JSON.parse(text);
const events = trace.traceEvents.filter(event => event.ph !== "M");
if (trace.otherData.source !== "tracy" || events.length === 0) {
  console.error("FAIL: not a Tracy export, or no event");
  process.exit(1);
}
if (expected && readFileSync(expected, "utf8") !== text) {
  console.error("FAIL: the WebAssembly converter's output differs from " + expected);
  process.exit(1);
}
console.log(`OK: ${events.length} events, ${trace.summary.zone_count} zones` + (expected ? ", identical to the native converter's" : ""));
process.exit(0);
