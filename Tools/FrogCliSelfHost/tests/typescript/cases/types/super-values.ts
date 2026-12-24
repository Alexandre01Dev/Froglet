class A {
  constructor(public x: number, public y = 1, public tags: string[] = []) {}
}
class B extends A {
  z: number;
  constructor(x: number, side = 2, tags: string[] = []) {
    super(x + side, side);
    this.z = side * 10;
    tags.push("b" + this.tags.length);
    this.tags = tags;
  }
}
class C extends B { more = this.z + 1; }
class D extends C { constructor() { super(1); } }
console.log(new B(1).x, new B(1, 5).z, new B(1).tags[0], new C(3).more, new C(3, 4).more, new D().more, new A(1).y);
const made = [new D(), new B(2)].map((one) => one.z);
console.log(made.join());
