class A {
  #id = 1;
  protected log: string[] = [];
  static made = 0;
  constructor(name = "a") { this.log.push("A " + name); A.made++; }
  get id() { return this.#id; }
  f(a = 1) { return "A" + a; }
  show(): string { return this.f() + this.label(); }
  label() { return "a"; }
  all() { return this.log.join("|"); }
}
class B extends A {
  #id = 2;
  size = 5;
  constructor(size?: number) { super("b"); if (size !== undefined) this.size = size; this.log.push("B " + this.size); }
  get id() { return super.id * 10 + this.#id; }
  f(a = 2) { return "B" + a + super.f(); }
}
class C extends B {
  twice = this.size * 2;
  label() { return super.label() + "c" + this.twice; }
  f(a = 3) { return super.f(a) + "!"; }
}
const c = new C(7), d = new C();
console.log(c.show(), c.f(9), c.id, c.all());
console.log(d.show(), d.twice, A.made, B.made);
A.made = 10; A.made += 5;
console.log(C.made);
const list: A[] = [new A(), new B(), c];
for (const one of list) console.log(one.show(), one.id);
class Counter {
  static #count = 0;
  static readonly limit = 3;
  static next(): number { if (Counter.#count >= this.limit) return -1; Counter.#count++; return Counter.#count; }
  static reset() { Counter.#count = 0; }
}
while (Counter.next() !== -1) { }
console.log(Counter.next());
Counter.reset();
console.log(Counter.next());
class Temp {
  private degrees = 0;
  readonly names: string[] = ["cold"];
  get value() { return this.degrees; }
  set value(to: number) { this.degrees = to < 0 ? 0 : to; this.names.push("set " + to); }
}
const temp = new Temp();
temp.value = -5; temp.value += 12; temp.value *= 2; temp.value++;
console.log(temp.value, temp.names.join());
