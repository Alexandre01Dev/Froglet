// The methods of an interface: a method, a getter, a function kept in a field, one that takes less.
interface Shape {
  readonly name: string;
  area(): number;
  scale(by: number, why?: string): Shape;
}
class Circle implements Shape {
  constructor(readonly name: string, private r: number) {}
  area(): number { return 3 * this.r * this.r; }
  scale(by: number): Circle { return new Circle(this.name + "*", this.r * by); }
}
class Square implements Shape {
  #side: number;
  constructor(side: number) { this.#side = side; }
  get name(): string { return "square " + this.#side; }
  area() { return this.#side * this.#side; }
  scale(by: number, why: string = "no reason") { return new Square(this.#side * by + why.length); }
}
const literal: Shape = {
  name: "nothing",
  area: () => 0,
  scale(by, why) { return new Square(by); },
};
const all: Shape[] = [new Circle("c", 1), new Square(2), literal];
for (const one of all) {
  console.log(one.name, one.area(), one.scale(2).name, one.scale(2, "why").area());
}
console.log(all.map((one) => one.area()).join("+"));
const run = (work: () => Shape): string => work().name;
console.log(run(() => all[1]), run(() => literal));
