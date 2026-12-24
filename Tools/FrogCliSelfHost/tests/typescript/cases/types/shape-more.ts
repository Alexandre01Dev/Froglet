interface Counted { count: number; note?: string; hit(by?: number): void }
interface Named { readonly name: string }
interface Both extends Counted, Named { }
type Maybe = Both | undefined;
class Button implements Both {
  count = 0; name: string; note?: string;
  onHit: (count: number) => void = (count) => {};
  constructor(name: string) { this.name = name; }
  hit(by = 1) { this.count += by; this.onHit(this.count); }
}
class Loud extends Button { hit(by = 2) { super.hit(by * 10); this.note = "loud"; } }
function press(it: Counted, times: number): number { for (let i = 0; i < times; i++) it.hit(); it.count++; it.count += 2; it.count *= 2; it.note = (it.note ?? "") + "!"; return it.count; }
const seen: number[] = [];
const button = new Button("b"), loud = new Loud("l");
button.onHit = (count) => { seen.push(count); };
const literal: Both = { name: "x", count: 1, hit: (by) => { seen.push(by ?? -1); } };
console.log(press(button, 2), press(loud, 1), press(literal, 1), seen.join());
console.log(button.note, loud.note, literal.note ?? "none");
function first(all: Both[], name: string): Maybe { for (const one of all) if (one.name === name) return one; }
const all: Both[] = [button, loud, literal];
const got: Maybe = first(all, "l");
if (got) { got.hit(1); console.log(got.count, loud.count, got === loud, got === all[1], got !== button); }
console.log(first(all, "?")?.name ?? "nobody", first(all, "x")?.count);
const pick = (n: number): Named => n > 1 ? new Button("made") : n > 0 ? { name: "literal" } : button;
console.log(pick(2).name, pick(1).name, pick(0) === button);
let current: Named = button;
const names: string[] = [];
for (const next of [loud, literal]) { names.push(current.name); current = next; }
console.log(names.join(), current.name);
const held: { it: Named; more: Named[] } = { it: loud, more: [button, { name: "y" }] };
held.it = literal; held.more[0] = loud;
console.log(held.it.name + held.more.map((one) => one.name).join(""), held.more.length);
function swap(pair: { a: Named; b: Named }): void { const a = pair.a; pair.a = pair.b; pair.b = a; }
const pair: { a: Named; b: Named } = { a: button, b: loud };
swap(pair);
console.log(pair.a.name + pair.b.name);
