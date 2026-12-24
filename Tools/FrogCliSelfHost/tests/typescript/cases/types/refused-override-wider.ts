class A { v?: number; }
class B extends A { v = 3; }
console.log(new B().v);
