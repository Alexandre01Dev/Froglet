class A {
  name: string;
  constructor(name: string) { this.name = name; }
}
class B extends A {}
class C extends B {}
console.log(new C("deep").name);
