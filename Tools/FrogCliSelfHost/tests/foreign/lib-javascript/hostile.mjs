// Every function of two libraries, called with whatever JavaScript has: each call gives an answer or an error, and the libraries
// are as right after them as before. `node hostile.mjs 7` begins elsewhere.
import * as club from "./out/javascript/club/index.mjs";
import * as more from "./out/javascript/more/index.mjs";

let seed = Number(process.argv[2] ?? 1);
const random = (below) => {
    seed = (seed * 1103515245 + 12345) & 0x7fffffff;
    return seed % below;
};
const pick = (list) => list[random(list.length)];
const kim = () => ({ name: "Kim", level: "Club", rating: 1, seat: { row: 1, seat: 2 }, friends: ["a"], points: new Map([["a", 1]]) });
const dead = new club.Game("dead");
dead.dispose();
const alive = [new club.Game("a"), new club.Timed("b", 1), new more.Box(1), new more.Crate(2), new club.Bell(() => {})];
const fails = () => {
    throw new Error("in it");
};
const makers = [
    // Values of every kind, near the limits of the numbers and of the texts.
    () => undefined, () => null, () => true, () => NaN, () => -0, () => random(300) - 150, () => 2 ** 53, () => 1.5, () => 1e308, () => 5n, () => -(2n ** 70n),
    () => "", () => "é🐸\0", () => "\ud800x", () => "Club", () => "Left", () => Symbol("s"), () => new Date(), () => /x/, () => Promise.resolve(1),
    () => [], () => [1, "a", null], () => new Array(3), () => ["a", "b"], () => new Set([1, 2]), () => new Map([["a", 1], [2, "b"]]), () => ({}), () => ({ a: 1, b: 2, c: 3 }),
    kim, () => [kim(), kim()], () => ({ kind: "Win", value: "x" }), () => ({ kind: "Match", value: [{ kind: "Draw" }] }),
    () => new Uint8Array(random(100)), () => Buffer.from("abc"), () => new Float64Array(3), () => new ArrayBuffer(8),
    // Functions that fail, give what they should not, or a promise.
    () => () => {}, () => fails, () => () => pick(alive), () => (x) => x, () => async () => 1,
    // Objects of the library: alive, let go of, of a class of this program, or that only look like one.
    () => dead, () => pick(alive), () => Object.create(null), () => Object.create(club.Game.prototype), () => new Proxy(pick(alive), {}), () => new (class extends club.Game {})("mine"),
    // What runs code of its own while it is read, which calls the libraries in its turn.
    () => new Proxy({}, { get: (_, key) => (key === Symbol.toPrimitive ? undefined : (more.echo("inside"), pick(alive))), has: () => true }),
    () => ({ get name() { return fails(); } }), () => ({ ...kim(), get level() { return club.promote(kim()).level; } }), () => ({ toString: fails }),
    () => ({ [Symbol.iterator]: () => ({ next: fails }) }), () => ({ [Symbol.iterator]: 3 }), () => (function* () { yield "a"; club.each(["x"], () => 1); yield "b"; })(),
    () => { const ring = { name: "ring", inside: [] }; ring.next = ring; return ring; },
];

const calls = [];
for (const [name, value] of [...Object.entries(club), ...Object.entries(more)]) {
    // What the library is told to forget or to call later would change what the others give.
    if (typeof value !== "function" || name === "listen") continue;
    if (!/^[A-Z]/.test(name)) {
        calls.push(value);
        continue;
    }
    calls.push((...given) => new value(...given));
    for (const own of Object.getOwnPropertyNames(value.prototype)) {
        calls.push((self, ...given) => {
            const found = Reflect.get(value.prototype, own, self);
            return typeof found === "function" ? found.apply(self, given) : Reflect.set(value.prototype, own, given[0], self);
        });
    }
}

const kinds = new Set(), promises = [];
const failed = (error) => kinds.add(error.constructor.name);
for (let turn = 0; turn < 40000; turn++) {
    const given = Array.from({ length: random(5) }, () => pick(makers)());
    try {
        const made = pick(calls)(...given);
        if (made instanceof Promise) promises.push(made.catch(failed));
    } catch (error) {
        failed(error);
    }
    if (turn % 4000 === 0) await Promise.all(promises.splice(0));
}
await Promise.all(promises);
console.log("only errors:", [...kinds].every((kind) => ["Error", "TypeError", "RangeError", "ClubError", "MoreError"].includes(kind)), kinds.has("TypeError"));
console.log("still right:", club.half(9), more.sumTriple({ a: 1, b: 2, c: 3 }), club.each(["a", "b"], (name, place) => place), club.promote(kim()).rating);
