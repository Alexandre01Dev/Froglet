class A { f(a = 1) { return "A" + a; } }
class B extends A { f(a = 2, b = "!") { return super.f(a) + b; } }
console.log(new B().f(1, "?"));
