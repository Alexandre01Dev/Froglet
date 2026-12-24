class A {
  n: number;
  constructor(n: number) {
    this.n = n;
  }
}
class B extends A {
  constructor(n: number) {
    const twice = n * 2;
    super(twice);
  }
}
console.log(new B(4).n);
