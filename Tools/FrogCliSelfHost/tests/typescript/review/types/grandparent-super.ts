class A {
  name: string;
  constructor(name: string) { this.name = name; }
}
class B extends A {}
class C extends B {
  constructor() { super("given"); }
}
console.log(new C().name);
