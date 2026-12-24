class A {
  n: number;
  constructor(n: number) {
    this.n = n;
  }
}
class B extends A {}
class C extends B {}
console.log(new C(4).n);
