interface Named { name: string }
class Dog { name = "Rex"; bark(): string { return "woof"; } }
const named: Named = { name: "x" };
const dog = named as Dog;
console.log(dog.name);
