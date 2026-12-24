interface Named { name: string }
class Animal { name = "animal"; legs = 4; }
class Dog extends Animal { name = "dog"; bark() { return "wuff"; } }
class Robot { name = "robot"; }
function show(it: Named): string { return it.name; }
function legs(it: Animal): number { return it.legs; }
const dogs = [new Dog(), new Dog()], robots = [new Robot()];
console.log(dogs.map(show).join(), robots.map(show).join(), dogs.map(legs).join());
console.log(dogs.map((dog) => show(dog) + legs(dog)).join(), dogs.filter((dog) => dog.bark() === "wuff").length);
function each(all: Dog[], use: (dog: Dog) => string): string { let text = ""; for (const one of all) text += use(one); return text; }
console.log(each(dogs, show), each(dogs, (dog) => dog.bark()), each(dogs, (it: Animal) => "" + it.legs));
const make: () => Named = () => new Dog();
const makers: (() => Named)[] = [make, () => new Robot(), () => ({ name: "literal" })];
console.log(makers.map((one) => one().name).join());
const pick = (first: boolean): Named => { if (first) return new Dog(); return { name: "none" }; };
console.log(pick(true).name, pick(false).name);
class Holder { use: (it: Animal) => string; constructor(use: (it: Animal) => string) { this.use = use; } run(dog: Dog) { return this.use(dog); } }
console.log(new Holder(show).run(new Dog()), new Holder((it) => it.name + it.legs).run(new Dog()));
