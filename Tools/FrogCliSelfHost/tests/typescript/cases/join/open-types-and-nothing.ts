// The two repairs together: open types with null, setters with ??=, statics with narrowing, methods given as values.
interface Named { name: string; nick?: string; area(): number; }
class Dog { name = "Rex"; nick?: string; constructor(public size: number) {} area(): number { return this.size * 2; } }
class Box { name: string; nick?: string; constructor(name: string, public w: number, public h: number) { this.name = name; } area(): number { return this.w * this.h; } }
class Counter {
  static total = 0;
  static last?: string;
  private kept = 1;
  get value(): number { return this.kept; }
  set value(v: number) { this.kept = v * 2; Counter.total += 1; }
  static note(text: string): number { Counter.last = text; Counter.total += 1; return Counter.total; }
}
function pick(on: boolean): Named | undefined { return on ? new Dog(3) : undefined; }
const all: Named[] = [new Dog(4), new Box("b", 2, 5), { name: "plain", area: () => 7 }];
for (const one of all) { console.log(one.name, one.nick ?? "none", one.area()); }
all[0].nick ??= "Bob";
all[1].nick = all[0].nick;
console.log(all.map((x) => x.nick ?? "-").join(), all[1].nick);
console.log(pick(true)?.name, pick(false)?.name, pick(true)?.area(), pick(false)?.nick?.length);
const c = new Counter();
c.value = 4; c.value += 3; c.value++;
console.log(c.value, Counter.total, Counter.last);
Counter.note("x");
if (Counter.last !== undefined) { console.log(Counter.last.length, Counter.last + "!"); }
if (Counter.last === undefined) { console.log("no"); } else { console.log("yes", Counter.last); }
Counter.last = undefined;
console.log(Counter.last ?? "gone", Counter.total);
const best: Named = Counter.total > 2 ? new Dog(1) : new Box("z", 1, 1);
console.log(best.name, best.area());
let found: Named | null = null;
for (const one of all) { if (one.area() > 7 && (found === null || one.area() < found.area())) { found = one; } }
console.log(found === null ? "none" : found.name, found?.area());
function total(xs: Named[], from: number = 0): number { let t = from; for (const x of xs) { t += x.area(); } return t; }
console.log(total(all), total([new Dog(2), new Dog(3)], 1), total([]));
const dogs: Dog[] = [new Dog(1), new Dog(2)];
console.log(total(dogs), total([...dogs, ...all]), [...dogs, all[1]].length);
