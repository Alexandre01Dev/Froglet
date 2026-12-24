let a: string | null = null;
let b: string | undefined;
let c: number | null = null;
console.log(a, b, c, `${a} ${b} ${c}`, "" + a + b);
console.log(a === null, a == null, a == undefined, a !== null, b === undefined, b == null, b !== undefined);
console.log(a === undefined, b === null, a !== undefined, b !== null);
function find(n: number): string | null { return n > 1 ? null : "found"; }
console.log(find(1), find(2), find(2) === null, find(1) !== null, find(2) === undefined);
const later = (n: number): string | undefined => { if (n > 1) return "late"; };
console.log(later(1), later(2));
let x: number | null = 5;
console.log(x === 5, x !== 5, x);
x = null;
console.log(x === null, x);
interface Row { id: number; note?: string; parent: number | null; done?: boolean }
const row: Row = { id: 1, parent: null };
console.log(row.note, row.parent, row.done, row.note === undefined, row.parent === null);
const full: Row = { id: 2, parent: 1, note: "n", done: false };
console.log(full.note, full.parent, full.done, full.parent === row.id);
console.log(undefined, null, `${undefined}`, undefined === undefined, null == undefined);
let y: number | undefined = 1;
const clear = (): void => { y = undefined; };
if (y !== undefined) { clear(); console.log(y, y === undefined, y ?? "gone"); }
const pair: (string | undefined)[] = ["a", undefined, "c"];
console.log(pair.join("-"), pair[1], pair[1] === undefined, pair[7], pair.length, pair.includes(undefined));
