// A class, a literal and another interface go where an interface is asked for.
interface Named { name: string; }
interface Priced { name: string; price: number; }
class Dog {
  name: string;
  constructor(name: string) { this.name = name; }
  rename(to: string): void { this.name = to; }
}
class Puppy extends Dog {
  age = 1;
}
function label(it: Named): string { return `<${it.name}>`; }
function longest(all: Named[]): string {
  let best = "";
  for (const one of all) { if (one.name.length > best.length) best = one.name; }
  return best;
}
const dog = new Dog("Rex");
const tea: Priced = { name: "tea", price: 2 };
const plain = { name: "plain" };
console.log(label(dog), label(new Puppy("Bit")), label(tea), label(plain), label({ name: "here" }));
dog.rename("Rexy");
const kept: Named = dog;
dog.rename("Last");
console.log(kept.name, longest([dog, tea, plain]));
const dogs = [dog, new Puppy("Bitty")];
console.log(longest(dogs));
function pick(first: boolean): Named { return first ? dog : tea; }
console.log(pick(true).name, pick(false).name);
let maybe: Named | undefined = undefined;
console.log(maybe?.name ?? "nobody");
maybe = dog;
console.log(maybe.name, maybe === kept);
