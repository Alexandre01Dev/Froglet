class A {
  constructor() {
    console.log(this.label());
  }
  label(): string {
    return "a";
  }
}
class B extends A {
  tag = "tag";
  label(): string {
    return "b " + this.tag;
  }
}
console.log(new B().label());
