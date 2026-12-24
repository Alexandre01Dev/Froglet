class A {
  n: number;
  constructor(n: number) {
    this.n = n;
  }
}
class B extends A {}
class C extends B {
  constructor() {
    super(6);
  }
}
console.log(new C().n);
