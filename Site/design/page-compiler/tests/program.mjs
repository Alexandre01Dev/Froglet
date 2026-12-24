// Runs one built module on a page runtime, in a thread of its own (examples.mjs): each line it prints, then how it ends.
import { parentPort, workerData } from "node:worker_threads";
const say = (kind) => (...a) => parentPort.postMessage([kind, a.map(String).join(" ")]);
console.log = say("out");
console.error = say("err");
const { run } = await import(workerData.runtime);
try { run(JSON.parse(workerData.module)); } catch (e) { parentPort.postMessage(["threw", String(e?.message ?? e)]); }
