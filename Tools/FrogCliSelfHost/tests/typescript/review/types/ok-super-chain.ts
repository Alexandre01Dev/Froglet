class A { name(): string { return "A"; } hello(): string { return "I am " + this.name(); } }
class B extends A { name(): string { return super.name() + "B"; } }
class C extends B { name(): string { return super.name() + "C"; } }
const one: A = new C();
console.log(one.hello(), new B().hello());
