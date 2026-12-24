interface Named { name: string }
class Dog { name = "dog"; bark() { return "wuff"; } }
class Cat { name = "cat"; lives = 9; }
const dog = new Dog();
function show(it: Named, more?: Named): string { return it.name + (more?.name ?? ""); }
const flags = [true, false];
for (const yes of flags) {
  console.log(show(yes ? { name: "a" } : dog), show(yes ? dog : { name: "b" }), show(yes ? { name: "c" } : { name: "d" }), show(dog, yes ? undefined : { name: "e" }));
}
let maybe: Named | undefined;
console.log((maybe ?? { name: "none" }).name, show(maybe ?? dog));
maybe = dog;
console.log((maybe ?? { name: "none" }).name);
const all: Named[] = [{ name: "first" }, dog, new Cat()];
console.log(all.map(show2).join(), [{ name: "x" }].map((one) => one.name).join());
function show2(it: Named): string { return "<" + it.name + ">"; }
const grid: Named[][] = [[{ name: "p" }, dog], [new Cat()], []];
console.log(grid.map((row) => row.map((one) => one.name).join("+")).join("/"));
const make = (n: number): Named => n === 0 ? { name: "zero" } : n === 1 ? new Dog() : n === 2 ? new Cat() : { name: "many" };
console.log(make(0).name, make(1).name, make(2).name, make(3).name);
class Box { it: Named = { name: "start" }; swap(it: Named = { name: "default" }): Named { const old = this.it; this.it = it; return old; } }
const box = new Box();
console.log(box.swap().name, box.swap(dog).name, box.swap({ name: "z" }) === dog, box.it.name);
function pickAll(yes: boolean): Named[] { return yes ? [dog] : [{ name: "one" }, new Cat()]; }
console.log(pickAll(true).length, pickAll(false).map((one) => one.name).join());
const gaps: (number | undefined)[][] = [[1, undefined], [2], [undefined]];
console.log(gaps.map((row) => row.map((one) => one ?? 0).join("+")).join());
let over: Named[] | undefined;
console.log((over ?? [new Cat(), dog]).length, (over ?? [dog])[0].name);
class Pup extends Dog { age = 1; }
const kennels: Dog[][] = [[new Pup()], [dog, new Pup()]];
kennels[0].push(dog);
console.log(kennels.map((row) => row.length).join(), kennels[1][1].bark());
const words: (string | undefined)[] = ["a", undefined, "c"];
console.log(words.map((word) => word === undefined ? "-" : word).join(""), words.length);
