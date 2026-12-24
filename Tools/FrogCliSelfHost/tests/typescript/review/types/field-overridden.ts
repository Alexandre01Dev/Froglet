class Animal { sound = "none"; speak(): string { return this.sound; } }
class Cat extends Animal { sound = "meow"; }
console.log(new Cat().speak(), new Animal().speak());
