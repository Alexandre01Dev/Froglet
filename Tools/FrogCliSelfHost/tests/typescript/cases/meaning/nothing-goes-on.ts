const xs = [5, 6], words = ["a"];
function last(all: string[]): string | undefined { return all[all.length - 1]; }
function at(all: number[], i: number): number | undefined { if (i < 0) return undefined; return all[i]; }
function either(i: number) { if (i < 0) return undefined; return xs[i]; }
const pick = (i: number): number | undefined => xs[i];
const chosen = (i: number, up: boolean): number | undefined => (up ? xs[i + 1] : xs[i]);
console.log(last(words), last([]), at(xs, 0), at(xs, 5), at(xs, -1), pick(1), pick(2), either(1), either(4), either(-4));
console.log(chosen(0, true), chosen(1, true), chosen(1, false), chosen(7, false));
function show(n?: number, s: string = "none"): string { return `${n} ${s}`; }
console.log(show(xs[9]), show(xs[1], words[3]), show(xs[0], words[0]));
const kept: number | undefined = xs[3];
console.log(kept, kept === undefined, kept ?? "gone");
let moving: string | undefined = words[0]; moving = words[1];
console.log(moving, last(words) === "a" ? "yes" : "no");
class Box { value?: number; other: number | undefined = xs[8]; constructor(value?: number) { this.value = value; } set(value: number | undefined): void { this.value = value; } }
const box = new Box(xs[2]); console.log(box.value, box.other); box.set(xs[1]); console.log(box.value); box.value = xs[4]; console.log(box.value);
interface Pair { one?: number; two: string | undefined }
const pair: Pair = { one: xs[7], two: words[5] }; console.log(pair.one, pair.two);
const all: (number | undefined)[] = [xs[0], xs[6]]; all.push(xs[9]); all[3] = xs[1]; all[4] = xs[3];
console.log(all.length, all.join("-"), all[1], all[3]);
const mixed = xs.map((x, i): number | undefined => xs[i + 1]); console.log(mixed[0], mixed[1], mixed.length);
const next = box.value ?? xs[9] ?? 3; console.log(next);
const found: number | undefined = box.value ?? xs[9]; console.log(found);
const names = xs.length > 5 ? words[0] : undefined; console.log(names);
const past = xs.length > 1 ? words[4] : undefined; console.log(past, typeof1(past));
function typeof1(s?: string): string { return s === undefined ? "nothing" : s; }
let cleared: number | undefined = 3; const clear = (): void => { cleared = undefined; };
if (cleared !== undefined) { clear(); console.log(show(cleared)); }
const up = xs.length > 0;
console.log(up ? xs[9] : 1, up ? xs[1] : 2, (up ? xs[7] : 1) ?? "right", xs[9] ?? xs[8] ?? xs[1], words[4] || words[5] || "past", xs[9] && 5, xs[0] && xs[9], `${up ? words[3] : "a"}`);
const boxes = [new Box(3)];
console.log(boxes[0] && boxes[0].value, boxes[4] && boxes[4].value, boxes[4]?.value, (boxes[4] ?? boxes[0]).value, (boxes[3] || boxes[2]) === undefined, boxes[1] ? "there" : "none");
const text: string = words[0] && "found"; const count: number = xs[0] && xs[1]; console.log(text, count);
if ((up ? xs[9] : 1) === undefined) console.log("not there");
function firstOf(all: Box[], wanted: number): Box | undefined { return all[wanted] || all[0]; }
console.log(firstOf(boxes, 5)?.value, firstOf([], 5)?.value, firstOf([], 5) === undefined);
