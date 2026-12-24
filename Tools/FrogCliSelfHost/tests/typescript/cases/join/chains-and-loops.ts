class Node1 { value: number; next: Node1 | null = null; constructor(value: number) { this.value = value; } }
class Stack { private top: Node1 | null = null; size = 0; push(v: number): this { const n = new Node1(v); n.next = this.top; this.top = n; this.size++; return this; } pop(): number | undefined { if (this.top === null) return undefined; const v = this.top.value; this.top = this.top.next; this.size--; return v; } peek(): number | undefined { return this.top?.value; } }
const s = new Stack().push(1).push(2).push(3);
let x: number | undefined; let seen = "";
while ((x = s.pop()) !== undefined) { seen += x + ","; }
console.log(seen, s.size, s.peek());
interface Ev { kind: string; at: number; note?: string }
const evs: Ev[] = [{ kind: "a", at: 1 }, { kind: "b", at: 2, note: "hey" }];
function show(e: Ev, up?: boolean): string { const n = e.note; return (up ? e.kind.toUpperCase() : e.kind) + e.at + (n ? "(" + n + ")" : ""); }
console.log(evs.map((e) => show(e)).join("|"), show(evs[1], true));
let cur: Ev | undefined = evs[0]; let steps = 0;
do { steps += cur.at; cur = steps < 3 ? evs[1] : undefined; } while (cur);
console.log(steps, cur?.kind);
const big = evs.filter((e) => e.note).length; console.log(big, evs[5]?.kind, evs[1].note!.length);
class Reg { static items: string[] = []; static count = Reg.items.length; static add(s: string) { Reg.items.push(s); Reg.count += 1; return Reg.items.length; } }
console.log(Reg.add("p"), Reg.add("q"), Reg.count, Reg.items.join("+"));
function fact(n: number): number { return n <= 1 ? 1 : n * fact(n - 1); }
const even = (n: number): boolean => n === 0 ? true : odd(n - 1); const odd = (n: number): boolean => n === 0 ? false : even(n - 1);
console.log(fact(10), even(10), odd(7));
let opt: { f?: (n: number) => number } = {}; console.log(opt.f?.(2)); opt.f = (n) => n * 3; console.log(opt.f?.(2), opt.f(5));
const m = evs.reduce((a, e) => a + e.at, 0) / 0; console.log(m, -0, [1, undefined, 3].length, `${undefined}`, 0.1 + 0.2);
