class Animal { constructor(public name: string) {} }
class Dog extends Animal { bark() { return this.name + "!"; } }
function fill(all: Animal[]) { all.push(new Animal("cat")); }
const dogs = [new Dog("rex")];
fill(dogs);
console.log(dogs.length);
