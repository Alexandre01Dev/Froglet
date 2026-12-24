class A {
  n = 1;
  constructor() {
    console.log("A", this.n);
  }
  name(): string {
    return "a" + this.n;
  }
}
class B extends A {
  m: number = this.n + 1;
  constructor() {
    super();
    console.log("B", this.m);
  }
  name(): string {
    return "b" + super.name();
  }
}
console.log(new B().name());
