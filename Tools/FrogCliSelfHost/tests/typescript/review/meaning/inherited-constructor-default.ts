class A {
  n: number;
  constructor(n = 3) {
    this.n = n;
  }
}
class B extends A {}
console.log(new B().n, new B(4).n);
