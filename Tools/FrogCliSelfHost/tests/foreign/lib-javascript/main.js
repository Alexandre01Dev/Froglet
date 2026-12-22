// Every kind of value of club.flet, from JavaScript: what goes and comes, what is refused, what is let go of.
"use strict";
const assert = require("node:assert/strict");
const { Worker, isMainThread, parentPort, workerData } = require("node:worker_threads");
const club = require("./out/javascript/club");
const { Bell, ClubError, Ending, Game, Level, Named, Timed } = club;
const { native } = require("./out/javascript/club/library.cjs");

const refused = (what, call) => {
    try {
        console.log(`${what}: ${call()}, which should have been refused`);
    } catch (wrong) {
        console.log(`${what}: ${wrong.name}: ${wrong.message}`);
    }
};

/** Until the engine has let go of all that nothing uses, and told the library. */
async function settle(count) {
    for (let turn = 0; turn < 200 && native.count() > count; turn++) {
        globalThis.gc();
        await new Promise((done) => setTimeout(done, 5));
    }
    return native.count();
}

function values() {
    console.log(club.area(3), club.area(2, 5), club.widths(-1, 2, 3, 4, 0.5, true));
    console.log(club.greeting(), "|", club.greeting("Zoé 🐸", 2, true, "ça va"), "|", club.greeting(undefined, 3), "|", club.greeting("a\0b").length);
    console.log(club.turned({ from: { row: 1, seat: 2 }, open: false, size: 1.5 }));
    console.log(club.next(null), club.next(Level.Club), club.next("Master"), club.half(9), club.half(null), club.half(undefined));

    const kim = { name: "Kim", level: Level.Club, rating: null, seat: { row: 3, seat: 4 }, friends: ["Zoé", "Lou"], points: new Map([["a", 1], ["b", 2]]) };
    const promoted = club.promote(kim);
    console.log(promoted);
    console.log(club.ratings([kim, promoted]), club.levels(new Set([kim])), club.byLevel(new Map([[Level.Club, ["a", "b"]], [Level.Master, []]])));
    // What may be null may be missing, any iterable is a list, and an object is a map of texts.
    console.log(club.promote({ name: "lou", level: "Beginner", friends: (function* () { yield "Kim"; })(), points: { x: -1 } }).points);

    console.log(club.endings().map(club.told));
    console.log(club.told(Ending.Match([Ending.Draw, Ending.After(Ending.Win("x"), null), { kind: "Score", value1: 1, value2: 2.5 }])));
    for (const ending of club.endings()) {
        switch (ending.kind) {
            case "Draw": console.log("a draw", ending === Ending.Draw); break;
            case "Score": console.log("score", ending.value1, ending.value2); break;
        }
    }
    assert.deepEqual(club.endings(), [Ending.Draw, Ending.Win("Zoé"), Ending.Score(3, 0.5), Ending.Match([Ending.Draw, Ending.Win("Kim")]), Ending.After(Ending.Draw, Level.Club)]);
    const folder = { name: "a", inside: [], next: null };
    assert.deepEqual(club.deepest(folder), { name: "a/", inside: [folder, folder], next: folder });
    console.log(club.reversed(Buffer.from("abc\0")), club.reversed(new Uint8Array()), club.lambda(1, 2), club.parse("four"));
}

function objects() {
    const games = club.games(2);
    console.log(games, games[1] instanceof Game, games[1].seconds, games[1].label());
    console.log(club.labels([{ game: games[1], note: null }, { game: Game.blitz(5), note: "fast" }]));
    console.log(club.busiest(null, null), club.busiest(games[0], null).title);
    games[0].play();
    games[0].moves += 3;
    Game.made += 10;
    console.log(club.busiest(games[0], games[1]).moves, Game.limit(), Timed.limit(), Game.made);
    const clock = new Timed("clock", 2.5);
    console.log(clock.title, clock.play(2), club.labelOf(clock), clock instanceof Timed, clock instanceof Named, {} instanceof Named);
    class Quick extends Timed {
        #turns = 1;
        constructor() { super("quick", 1); }
        play(count) { return super.play(count) + this.#turns; }
        label() { return "mine"; }
    }
    const quick = new Quick();
    // The library calls its own methods, not those of a class made here.
    console.log(quick.play(3), quick.label(), club.labelOf(quick), quick instanceof Quick);
    // What comes back is the very object that was given, that of a class of this program too.
    console.log(club.busiest(quick, null) === quick, club.chosen(games, (game) => games.includes(game)).every((game, k) => game === games[k]), new Set([...games, ...club.chosen(games, () => true)]).size);
    clock.dispose();
    clock.dispose();
    console.log(clock);
    refused("a game let go of", () => clock.play());
    refused("a game let go of, given", () => club.busiest(null, clock));
}

function functions() {
    console.log(club.each(["a", "Zoé 🐸"], (name, place) => { console.log([name, place]); return name.length; }));
    const games = club.games(3);
    console.log(club.chosen(games, (game) => game instanceof Timed).map((game) => game.title));
    const kim = { name: "Kim", level: Level.Club, rating: null, seat: null, friends: [], points: {} };
    console.log(club.changed(kim, (member) => ({ ...member, rating: (member.rating ?? 0) + 1 })).rating);
    console.log(club.played(() => new Game("new", 4)), club.played(() => null));
    console.log(club.attempt(() => {}), "|", club.attempt(() => null.x), "|", club.attempt(() => club.parse("")), "|", club.attempt(() => { throw "a text"; }));
    const rung = [];
    const bell = new Bell((number) => rung.push(number));
    bell.press();
    bell.press();
    // One call inside another, which writes where the first one has read.
    const nested = club.each(["ab", "c"], (name) => club.each([name, name], (inner) => club.reversed(Buffer.from(inner)).length + club.greeting(inner).length));
    bell.silence();
    bell.press();
    console.log(rung, nested);
    console.log(club.each(new Array(100000).fill("x"), () => 1));
    const own = new RangeError("mine");
    try {
        club.each(["a"], () => { throw own; });
    } catch (caught) {
        console.log("itself:", caught === own);
    }
}

function refusals() {
    refused("no number", () => club.parse(""));
    refused("a move back", () => new Game("g").play(-1));
    refused("an Int8 of 200", () => club.widths(200, 0, 0, 0, 0, false));
    refused("a UInt64 of -1", () => club.widths(0, 0, 0, -1, 0, false));
    refused("a UInt64 above the greatest Int", () => club.widths(0, 0, 0, 2n ** 63n, 0, false));
    refused("a Float32 too large", () => club.widths(0, 0, 0, 0, 1e300, false));
    refused("half a number", () => club.half(2.5));
    refused("no number at all", () => club.half(NaN));
    refused("2 ** 53", () => club.half(2 ** 53));
    refused("a text for a number", () => club.half("9"));
    refused("a number for a text", () => club.greeting(3));
    refused("a number for a truth", () => club.greeting("a", 1, 1));
    refused("half a character", () => club.greeting("\ud800"));
    refused("a level of 3", () => club.next(3));
    refused("a level that is not one", () => club.next("Expert"));
    refused("a member for what has a label", () => club.labelOf({ label: () => "x" }));
    refused("a bell for a game", () => club.busiest(new Bell(() => {}), null));
    refused("a bell for what has a label", () => club.labelOf(new Bell(() => {})));
    refused("one member for several", () => club.ratings({}));
    refused("a text for a list", () => club.labels("ab"));
    refused("a list with a hole", () => club.each(["a", , "b"], () => 1));
    refused("a seat of 300", () => club.turned({ from: { row: 1, seat: 300 }, open: false, size: 1.5 }));
    refused("a table without a seat", () => club.turned({ from: { row: 1 }, open: false, size: 1.5 }));
    refused("an ending that is none", () => club.told({ kind: "Lost" }));
    refused("an ending that is a number", () => club.told(3));
    refused("a list for a map", () => club.byLevel([1]));
    refused("a level that is no key", () => club.byLevel(new Map([["x", []]])));
    refused("a list for bytes", () => club.reversed([1, 2]));
    refused("a number for a function", () => club.each(["a"], 3));
    refused("a function that gives a text", () => club.each(["a"], (name) => name));
    refused("a function that gives a promise", () => club.each(["a"], async () => 1));
    refused("a function that fails", () => club.each(["a"], () => null.x));
    refused("a Named made", () => new Named());
    refused("a method without its object", () => (0, Game.prototype.play)(1));
    let within = { name: "ring", inside: [], next: null };
    within.next = within;
    refused("a folder in itself", () => club.deepest(within));
    try {
        club.parse("");
    } catch (wrong) {
        console.log("its code:", wrong.code, wrong instanceof ClubError, wrong instanceof Error, wrong.stack.includes("main.js"));
    }
}

async function promises() {
    console.log(await club.halfAsync(9), await club.greetingAsync("Zoé 🐸"), await club.turnedAsync({ from: { row: 1, seat: 2 }, open: false, size: 1.5 }));
    const game = new Game("later");
    // In the order they are asked for, each with what it was given then.
    const answers = [1, 2, 3].map((count) => game.playAsync(count));
    const names = ["a", "b"];
    const labels = club.labelsAsync(names.map((note) => ({ game: new Game(note), note })));
    names.length = 0;
    globalThis.gc();
    console.log(await Promise.all(answers), await labels, (await club.gamesAsync(2))[1].label(), (await club.busiestAsync(game, null)).moves);
    await assert.rejects(club.parseAsync(""), { name: "ClubError", code: "EMPTY" });
    await assert.rejects(club.halfAsync("9"), TypeError);
    async function asked() { await game.playAsync(-1); }
    await asked().catch((wrong) => console.log(wrong.code, wrong.stack.includes("at async asked")));
    const bell = new Bell(() => {});
    await bell.pressAsync().catch((wrong) => console.log(wrong.code, wrong.message));
}

/** What 8 threads do at once. */
function work(number) {
    let wrong = 0;
    for (let turn = 0; turn < 2000; turn++) {
        const game = new Game(`g${number}`, turn);
        if (game.play() !== turn + 1 || game.title !== `g${number}`) wrong++;
        // A function that calls the library, while the others wait for it.
        if (club.each(["a", "b"], (name, place) => club.half(turn) + place) !== Math.floor(turn / 2) * 2 + 1) wrong++;
        try {
            game.play(-1);
            wrong++;
        } catch (error) {
            if (error.code !== "NO_WAY_BACK") wrong++;
        }
    }
    return wrong;
}

async function main() {
    values();
    objects();
    functions();
    refusals();
    await promises();
    const many = "🐸".repeat(100000);
    console.log(club.greeting(many) === `hello ${many}`, club.reversed(new Uint8Array(1000000)).length, club.games(0), club.games(100000).length);
    console.log("left:", await settle(0));
    for (let turn = 0; turn < 100000; turn++) new Game("dropped");
    console.log("dropped:", native.count() >= 100000, "left:", await settle(0));

    const workers = Array.from({ length: 8 }, (_, number) => new Worker(__filename, { workerData: number }));
    const answers = await Promise.all(workers.map((worker) => new Promise((done, failed) => worker.once("message", done).once("error", failed))));
    console.log("8 threads:", answers.reduce((sum, wrong) => sum + wrong), "wrong answers");
}

if (isMainThread) {
    main();
} else {
    parentPort.postMessage(work(workerData));
}
