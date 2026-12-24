class Animal { constructor(public name: string) {} }
class Dog extends Animal { bark() { return this.name + "!"; } }
function names(all: Animal[]): string { return all.map((one) => one.name).join(" "); }
const dogs: Dog[] = [new Dog("rex"), new Dog("bit")];
const some: (Dog[] | undefined)[] = [dogs, undefined];
function maybe(all?: Animal[]) { return all ? names(all) : "none"; }
class Pack { all: Animal[] = dogs; }
console.log(names(dogs), maybe(dogs), maybe(), some.length);
const pack = new Pack();
dogs.push(new Dog("new"));
console.log(names(pack.all), pack.all === dogs);
const both = [new Dog("a"), new Animal("b")];
const also = [new Animal("b"), new Dog("a")];
console.log(names(both), names(also));
