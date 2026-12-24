class A { n = 1; }
class B extends A { m = 2; }
const bs = [new B()];
const as: A[] = bs;
as[0] = new A();
console.log(bs[0].n);
