class Counter {
  static made = 0;
  static readonly names: string[] = [];
  static last?: string;
  static #secret = 7;
  id: number;
  constructor(public name: string) {
    Counter.made++;
    Counter.names.push(name);
    Counter.last = name;
    this.id = Counter.next();
  }
  static next(): number { return Counter.made * 10 + this.#secret; }
  static make(name = "anon", times = 1) {
    for (let i = 1; i < times; i++) new Counter(name + i);
    return new Counter(name);
  }
  static get all(): string { return Counter.names.join(","); }
  static set secret(value: number) { Counter.#secret = value; }
  next(): string { return "next of " + this.id; }
}
class Special extends Counter {
  static kind = "special";
  kind() { return Special.kind + Special.made; }
}
const a = new Counter("a");
const b = Counter.make();
const c = Counter.make("c", 3);
console.log(a.id, b.id, c.id, Counter.made, Counter.all);
Counter.secret = 0;
Counter.made += 100;
console.log(Counter.next(), Counter.last ?? "none", new Special("s").kind(), a.next());
if (Counter.last !== undefined) console.log(Counter.last.length, Special.make("z").name);
const more = [1, 2].map((n) => Counter.made + n);
console.log(more.join());
