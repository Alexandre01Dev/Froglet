abstract class Shape { constructor(readonly id: number) {} abstract area(scale?: number): number; self(): this { return this; } label(): string { return `${this.id}:${this.area()}`; } }
class Sq extends Shape { side: number; next?: Shape; constructor(side: number, id?: number) { super(id ?? side * 10); this.side = side; } area(scale: number = 1): number { return this.side * this.side * scale; } grow(): this { this.side += 1; return this; } }
class Ci extends Shape { area(): number { return 3; } get kind(): string | undefined { return this.id > 5 ? "big" : undefined; } }
function fail(why: string): never { throw new Error(why); }
const shapes: Shape[] = [new Sq(2), new Ci(9)];
console.log(shapes.map((s) => s.label()).join(" "), shapes[0].area(3), shapes[1].area(3));
const sq = new Sq(1).grow().grow();
sq.next = shapes[1];
console.log(sq.side, sq.self().side, sq.next?.label(), sq.next.area(2));
const ci = new Ci(1);
console.log(ci.kind ?? "small", new Ci(7).kind ?? "small", ci.kind === undefined);
function get(k: string): number { const v = k === "a" ? 1 : k === "b" ? undefined : 3; return v ?? fail("no " + k); }
try { console.log(get("a"), get("c")); console.log(get("b")); } catch (e) { console.log("caught", (e as Error).message); } finally { console.log("done"); }
function sum(list: number[] | null, f: (x: number, i: number) => number | undefined): number { let t = 0; for (let i = 0; i < (list?.length ?? 0); i++) { const v = f(list![i], i); if (v === undefined) continue; t += v; } return t; }
console.log(sum([1, 2, 3], (x) => x * 2), sum(null, (x) => x), sum([4, 5, 6], (x, i) => i === 1 ? undefined : x));
function outer(): number { const a = twice(4); const k = 3; function twice(n: number): number { return n * 2; } const later = () => k + z; const z = 5; return a + later(); }
console.log(outer());
const o = { n: 2, run() { return 5; }, add: (a: number, b?: number) => a + (b ?? 10) };
console.log(o.run() + o.n, o.add(1), o.add(1, 2));
let t: { a?: { b: number } } = {};
console.log(t.a?.b, t.a?.b === undefined);
t.a = { b: 4 }; t.a.b *= 3; t.a.b **= 2;
console.log(t.a.b, t.a?.b);
switch (sq.side) { case 1: console.log("one"); break; case 3: { const w: Shape = sq; console.log("three", w.area()); } default: console.log("on"); }
let fs: ((x: number) => number)[] = []; for (let i = 0; i < 3; i++) { fs.push((x) => x + i); } console.log(fs.map((f) => f(10)).join());
