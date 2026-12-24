class A {
  kind = "a";
}
class B extends A {
  kind = "b";
}
console.log(new A().kind, new B().kind);
