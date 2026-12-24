class Animal {
  constructor(public name: string) {}
  child(): Animal { return new Animal(this.name + " jr"); }
  friend(): Animal | undefined { return undefined; }
  say(times: number, loud = false): string { return this.name.repeat(times) + (loud ? "!" : ""); }
  get self(): Animal { return this; }
}
class Dog extends Animal {
  tricks = 3;
  child(): Dog { return new Dog(this.name + " pup"); }
  friend(): Dog { return this; }
  say() { return "woof " + super.say(1, true); }
  get self(): Dog { return this; }
}
const dog = new Dog("rex");
const animal: Animal = dog;
console.log(dog.child().tricks, dog.friend().tricks, dog.say(), animal.say(3), animal.child().name, dog.self.tricks);
console.log(animal.friend()?.name ?? "none", new Animal("x").friend()?.name ?? "none", new Animal("ab").say(2));
