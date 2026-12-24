class Animal {
  parent(): Animal | undefined {
    return undefined;
  }
  name(): string {
    return "animal";
  }
}
class Dog extends Animal {
  parent(): Animal {
    return new Animal();
  }
}
console.log(new Dog().parent().name());
