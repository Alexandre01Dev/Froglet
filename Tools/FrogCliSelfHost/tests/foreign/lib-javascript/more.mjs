// What main.js has not, from an ES module: whole numbers of 64 bits, overloads, and what the library keeps when a thread ends.
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { Worker } from "node:worker_threads";
import * as more from "./out/javascript/more/index.mjs";
import * as club from "./out/javascript/club/index.mjs";
import { Box, Crate, MoreError, Odd, Shape, Side, show } from "./out/javascript/more/index.mjs";

const { native } = createRequire(import.meta.url)("./out/javascript/more/library.cjs");

const refused = (what, call) => {
    try {
        console.log(`${what}: ${call()}, which should have been refused`);
    } catch (wrong) {
        console.log(`${what}: ${wrong.name}: ${wrong.message}`);
    }
};

async function settle(count) {
    for (let turn = 0; turn < 200 && native.count() > count; turn++) {
        globalThis.gc();
        await new Promise((done) => setTimeout(done, 5));
    }
    return native.count();
}

function numbers() {
    const all = [0, -0, 1, -1, 2 ** 31, -(2 ** 31), 2 ** 32, -(2 ** 32) - 1, 2 ** 48 + 7, Number.MAX_SAFE_INTEGER, Number.MIN_SAFE_INTEGER];
    console.log("the same, alone and in bytes:", all.every((n) => more.same(n) === n + 0), all.every((n) => {
        const span = more.widest([{ from: n, to: 1 }]);
        return span.from === n + 0;
    }));
    console.log(more.exact(2n ** 63n - 1n), more.exact(-(2n ** 63n)), more.exact(5), more.names([2n ** 60n, 7]));
    refused("the greatest Int, given", () => more.greatest());
    refused("one bigint too many", () => more.exact(2n ** 63n));
    refused("a bigint for an Int", () => more.same(1n));
    refused("half a bigint", () => more.exact(1.5));
    // The objects before a number that does not fit are not lost.
    refused("a number too large among objects", () => more.mixed(100));
    console.log(more.widest([{ from: 1, to: 3 }, { from: 0, to: 9 }]), more.widest([]), more.small(0.1), more.small(NaN), more.small(-Infinity));
}

function texts() {
    // Where the addon reads a text at once, in two times, in its own memory, and where one unit of the string is two or three bytes.
    let wrong = 0;
    for (const letter of ["a", "é", "€", "🐸", "\0", "\ufeff"]) {
        for (const count of [0, 1, 7, 8, 200, 250, 255, 256, 257, 337, 340, 341, 342, 509, 510, 511, 512, 1010, 1018, 1019, 1020, 1024, 5000, 70000]) {
            if (more.echo(letter.repeat(count)) !== letter.repeat(count)) wrong++;
        }
    }
    console.log("texts of every length:", wrong, "wrong");
}

async function overloads() {
    console.log(show(1), show("a"), show("a", 3), show(true), show([1, 2]), show(new Set([1])), show(new Map([["a", 1]])), show(Shape.Dot), show(new Box(4)), show({ a: 1, b: 2, c: 3 }), show(() => 1));
    console.log(new Box(3).size, new Box(new Box(4)).size, new Box("hello").size, new Box("hello", 2).size, new Box(1).with(2).size, new Box(1).with(new Box(5)).size, Box.of([1, 2, 3]).size, Box.of(() => 8).size);
    const crate = new Crate(6);
    console.log(crate.with("oranges"), crate.with(1).size, crate.with(new Box(2)).size, crate instanceof Box, show(crate));
    console.log(more.turnSide(Side.Left), more.turnString("Left"), more.sumPair({ a: 1, b: 2 }), more.sumTriple({ a: 1, b: 2, c: 3 }), more.load(), more.loadAsync());
    refused("a form that is none", () => show(null));
    refused("too many values", () => show("a", 1, 2));
    refused("a box of a truth", () => new Box(true));
    refused("alone, it says what is wrong", () => show("a", "b"));
    const odd = new Odd();
    const names = [[1], [new Box(1), new Box(2)], [1, 2, 3], { a: 4, b: 0 }, ["1", "2", "3", "4", "5"], 6, "seven..", { a: 1, b: 1 }];
    console.log(more.mine(...names), await more.mineAsync(...names));
    console.log(odd.name, odd.constructor_(), odd.then_(2), odd.dispose(), Odd.prototype_(), more.require(1, 2), more.mod(9, 4), more.then_(), more.delete_(4), more.then);
}

/** The same object of the library is the same object here, until this program lets go of it. */
async function identities() {
    const kept = new Box(41), crate = new Crate(42);
    more.store(kept);
    more.store(crate);
    let dropped = new Box(43);
    more.store(dropped);
    const first = more.storedBoxes();
    console.log(first[0] === kept, first[1] === crate, first[2] === dropped, more.storedBoxes()[2] === (await more.storedBoxesAsync())[2]);
    kept.dispose();
    dropped = first[2] = undefined;
    await settle(1);
    const again = more.storedBoxes();
    console.log(again.map((box) => box.size), again[0] === kept, again[0] === more.storedBoxes()[0], again[1] === crate, again[1] instanceof Crate);
    // Made and let go of many times where others were.
    let wrong = 0;
    for (let turn = 0; turn < 20000; turn++) {
        const box = new Box(turn), same = box.with(0);
        if (box === same || same.size !== turn) wrong++;
        box.dispose();
        if (turn % 3 === 0) same.dispose();
    }
    console.log(wrong, "wrong");
}

/** A worker that runs `code`, with the library as `more`; what it posts, and how it ended. */
function thread(code, terminated) {
    const text = `const { parentPort } = require("node:worker_threads"); const more = require(${JSON.stringify(import.meta.dirname + "/out/javascript/more")}); ${code}`;
    const worker = new Worker(text, { eval: true });
    const said = [];
    worker.on("message", (message) => {
        said.push(message);
        if (terminated) worker.terminate();
    });
    return new Promise((done, failed) => worker.once("error", failed).once("exit", () => done(said)));
}

async function threads() {
    // A function of another thread is not called on this one, not even once that thread has ended.
    const heard = [];
    more.listen((text) => heard.push(text));
    console.log(more.tell("one"), heard);
    const worker = new Worker(`const more = require(${JSON.stringify(import.meta.dirname + "/out/javascript/more")});
        more.listen(() => 100);
        require("node:worker_threads").parentPort.once("message", () => {}).postMessage("listens");`, { eval: true });
    await new Promise((done) => worker.once("message", done));
    refused("a function of another thread", () => more.tell("two"));
    await worker.terminate();
    refused("a function of a thread that ended", () => more.tell("three"));
    more.deafen();
    console.log(more.tell("four"), heard);
    refused("a box posted to another thread", () => structuredClone(new Box(1)));

    // What a thread held is let go of when it ends, however it does; what the library stored of it stays.
    console.log(await thread(`const boxes = Array.from({ length: 1000 }, (_, k) => new more.Box(k)); parentPort.postMessage(more.store(boxes[7]));`), more.storedSizes());
    console.log(await thread(`globalThis.boxes = [new more.Box(1)]; parentPort.postMessage("ends"); for (;;) more.echo("x".repeat(1000));`, true));
    // (Deno lets a worker finish what it calculates, which has no end here.)
    if (!globalThis.Deno) console.log(await thread(`more.show(1); parentPort.postMessage("inside"); more.listen(() => { for (;;); }); more.tell("x");`, true));
    more.deafen();
    // Its promises go with it, those that wait too.
    console.log(await thread(`for (let k = 0; k < 500; k++) new more.Box(k).withAsync(1); parentPort.postMessage("waits");`, true), await more.sameAsync(4));
}

async function main() {
    numbers();
    texts();
    await overloads();
    await identities();
    await threads();

    // Two libraries at once, one called by a function given to the other.
    console.log(club.each(["a", "bb"], (name) => new Box(name).with(1).size), club.half(more.same(9)));
    await assert.rejects(more.greatestAsync(), RangeError);
    await assert.rejects(more.showAsync(null), TypeError);
    try {
        more.store("a box");
    } catch (wrong) {
        console.log(wrong instanceof MoreError, wrong.message);
    }
    console.log("left:", await settle(0));
}

await main();
// The last word is a function's: the program ends inside a call.
more.listen(() => process.exit(0));
more.tell("bye");
