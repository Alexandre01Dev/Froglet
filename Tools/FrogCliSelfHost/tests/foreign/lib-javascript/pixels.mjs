// A library that works on every core (std.parallel): its functions, called from here, call this program's on the thread that asked.
import { Worker, isMainThread, parentPort, threadId } from "node:worker_threads";
import { Counter, halves, squares, squaresAsync, told } from "./out/javascript/pixels/index.mjs";
if (isMainThread) {
    console.log(squares(1000), halves([2, 4]));
    try { halves([1]); } catch (wrong) { console.log(wrong.name, wrong.code, wrong.message); }
    const heard = [];
    console.log(told([1, 2, 3], (n) => { heard.push([n, threadId]); return n > 1; }), heard);
    console.log(told([1, 2], (n) => squares(n) > 1));
    const counter = new Counter();
    console.log(counter.add([1, 2, 3]), await counter.addAsync([4]), counter.count);
    let turns = 0; const timer = setInterval(() => turns++, 1);
    const long = await squaresAsync(300000); clearInterval(timer);
    console.log(long, "the program went on meanwhile:", turns > 3);
    const workers = Array.from({ length: 4 }, () => new Worker(new URL(import.meta.url)));
    console.log(await Promise.all(workers.map((worker) => new Promise((done, failed) => worker.once("message", done).once("error", failed)))));
} else {
    let sum = 0;
    for (let k = 0; k < 20; k++) sum += squares(50) + told([1, 2], () => true);
    parentPort.postMessage(sum);
}
