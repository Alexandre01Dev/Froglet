class A {
  name: string;
  constructor(name?: string) { this.name = name ?? "none"; }
}
class B extends A {}
console.log(new B().name, new B("b").name);
