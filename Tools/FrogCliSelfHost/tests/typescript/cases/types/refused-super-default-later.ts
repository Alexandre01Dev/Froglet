let made = 0;
function next() { made++; return made; }
class A { n: number; constructor(n: number) { this.n = n; } }
class B extends A { constructor(n = next()) { super(n); } }
console.log(new B().n);
