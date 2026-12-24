interface Animal { kind: string; age: number }
interface Dog extends Animal { kind: "dog"; tail: number }
const rex: Dog = { kind: "dog", age: 3, tail: 1 };
console.log(rex.kind, rex.age, rex.tail);
