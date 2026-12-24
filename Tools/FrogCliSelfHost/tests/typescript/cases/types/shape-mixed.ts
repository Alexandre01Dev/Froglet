interface Op { readonly name: string; run(n: number): number; }
interface Greeter { greet(name?: string): string; }
interface Link { value: number; next?: Link; }
class Add implements Op {
  name = "add";
  private by: number;
  constructor(by: number) { this.by = by; }
  run = (n: number): number => n + this.by;
}
class Twice {
  get name() { return "twice"; }
  run(n: number) { return n * 2; }
}
class Fixed { name = "fixed"; run() { return 42; } }
class Polite implements Greeter { greet(name = "you") { return "Hello " + name; } }
class Short { greet() { return "Hi"; } }
class Chain { value: number; next?: Chain; extra = "x"; constructor(value: number, next?: Chain) { this.value = value; this.next = next; } }
function all(ops: Op[], n: number): string {
  let text = "";
  for (const op of ops) { n = op.run(n); text += op.name + "=" + n + " "; }
  return text;
}
const more: Op = { name: "minus", run: (n) => n - 1 };
const square: Op = { name: "square", run(n) { return n * n; } };
console.log(all([new Add(3), new Twice(), new Fixed(), more, square], 1));
const greeters: Greeter[] = [new Polite(), new Short(), { greet: (name) => "Yo " + (name ?? "there") }];
for (const one of greeters) console.log(one.greet(), one.greet("Ann"));
function sum(link: Link | undefined): number { let total = 0; while (link) { total += link.value; link = link.next; } return total; }
console.log(sum(new Chain(1, new Chain(2, new Chain(3)))), sum({ value: 5, next: { value: 6 } }), sum(undefined));
class Box { op: Op; last?: Op; history: Op[] = []; constructor(op: Op) { this.op = op; }
  use(op: Op) { this.last = this.op; this.history.push(this.op); this.op = op; return this; } }
const add = new Add(1);
const box = new Box(add).use(new Twice()).use(more);
console.log(box.op === more, box.last === add, box.last?.name ?? "none", box.history.length, box.history[0] === add);
console.log(box.history.map((op) => op.name).join(), box.history.filter((op) => op.run(1) === 2).length);
const best = box.history.length > 1 ? box.history[0] : new Fixed();
console.log(best.name, best.run(1));
