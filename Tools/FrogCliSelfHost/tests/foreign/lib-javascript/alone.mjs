// Only workers load the library, one after the other: it goes on from one to the next. And a library that cannot start.
import { Worker } from "node:worker_threads";

const more = JSON.stringify(import.meta.dirname + "/out/javascript/more");
const work = (code) => new Promise((done, failed) => {
    const worker = new Worker(`const more = require(${more}); require("node:worker_threads").parentPort.postMessage(${code});`, { eval: true });
    let said;
    worker.on("message", (message) => { said = message; }).once("error", failed).once("exit", () => done(said));
});

for (let turn = 0; turn < 5; turn++) await work(`more.store(new more.Box(${turn}))`);
console.log("from five workers:", await work("more.storedSizes()"));
console.log("eight at once:", await Promise.all(Array.from({ length: 8 }, (_, k) => work(`more.sumTriple({ a: ${k}, b: 1, c: 1 })`))));

const { luck, luckAsync, UnluckyError } = await import("./out/javascript/unlucky/index.mjs");
for (const call of [luck, luck, luckAsync, luckAsync, luck]) {
    try {
        console.log(await call());
    } catch (wrong) {
        console.log(wrong instanceof UnluckyError, wrong.code, wrong.message);
    }
}
