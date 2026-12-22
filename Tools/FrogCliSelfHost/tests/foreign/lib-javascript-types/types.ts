// What TypeScript knows of two libraries. Deno checks it, then runs it.
import { area, Bell, busiest, chosen, ClubError, each, Ending, endings, Game, half, halfAsync, Level, type Member, Named, promote, ratings, reversed, Timed, widths } from "./out/javascript/club/index.mjs";
import { Box, Crate, exact, names, Odd, Side, turnSide } from "./out/javascript/more/index.mjs";

const kim: Member = { name: "Kim", level: "Club", rating: null, seat: { row: 1, seat: 2 }, friends: [], points: new Map() };
const promoted: Member = promote({ ...kim, level: Level.Beginner });
const rated: Map<string, number | null> = ratings(new Set([kim, promoted]));
console.log(promoted.level satisfies Level, rated.get("KIM") ?? 0);

/** An enum that holds something is known by its kind, and none is forgotten. */
function say(ending: Ending): string {
    switch (ending.kind) {
        case "Draw": return "draw";
        case "Win": return ending.value.toUpperCase();
        case "Score": return (ending.value1 + ending.value2).toFixed(1);
        case "Match": return ending.value.map(say).join(" and ");
        case "After": return `${say(ending.value1)} then ${ending.value2 ?? "nothing"}`;
    }
}
console.log([...endings(), Ending.Win("me")].map(say));

let last: Game | undefined;
{
    using game = new Timed("a clock", 1.5);
    const named: Named = game;
    const best: Game | null = busiest(game, null);
    console.log(named.label(), best === game, best instanceof Timed ? best.seconds : 0);
    game.moves += 2;
    last = game;
}
try {
    last.play();
} catch (error) {
    console.log((error as Error).message);
}

const id: bigint = exact(5), found: Map<bigint, string> = names([1n, 2]);
const box: Box = new Box("text", 2), label: string = new Crate(1).with("a"), larger: Box = new Crate(1).with(2);
console.log(id, found.size, box.size, label, larger.size, area(2), area(2, 3), turnSide(Side.Left), new Odd().dispose());

const bell = new Bell((number) => console.log("ring", number + 1));
bell.press();
const later: Promise<number | null> = halfAsync(9);
const bytes: Uint8Array = reversed(new Uint8Array([1, 2, 3]));
const kept: Game[] = chosen([new Game("a"), new Game("b", 3)], (game) => game.moves > 0);
console.log(await later, bytes[0], kept.length, each(["a", "bc"], (name, place) => name.length * place), widths(1, 2, 3, 4n, 5, true));
try {
    kept[0].play(-1);
} catch (error) {
    if (error instanceof ClubError) console.log(error.code.length, error.name);
}

/** Never run: TypeScript refuses each line, or `deno check` says that nothing is wrong with it. */
export function refused(): void {
    // @ts-expect-error: a text is no number
    half("9");
    // @ts-expect-error: a member has a level
    promote({ name: "x" });
    // @ts-expect-error: no such level
    promote({ ...kim, level: "Expert" });
    // @ts-expect-error: a record of the library does not change
    kim.name = "Lou";
    // @ts-expect-error: nor does a list that it gives as a property
    promoted.friends.push("x");
    // @ts-expect-error: the title is only read
    kept[0].title = "x";
    // @ts-expect-error: a text for a number that is written
    bell.presses = "1";
    // @ts-expect-error: what looks like a box is none
    new Crate(1).with({ size: 1, dispose() {} });
    // @ts-expect-error: the library gives a Named
    new Named();
    // @ts-expect-error: a function that gives a text
    each(["a"], (name) => name);
    // @ts-expect-error: a bigint is no Int
    half(1n);
    // @ts-expect-error: no form of area takes three numbers
    area(1, 2, 3);
    // @ts-expect-error: a promise is no number
    halfAsync(1).toFixed();
}
