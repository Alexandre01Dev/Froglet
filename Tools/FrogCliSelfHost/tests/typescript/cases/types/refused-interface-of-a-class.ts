class A { n = 1; }
interface B extends A { m: number }
const b: B = { n: 1, m: 2 };
console.log(b.m);
