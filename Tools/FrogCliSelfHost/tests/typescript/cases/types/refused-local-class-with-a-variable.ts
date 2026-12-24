function f(n: number) { class A { get() { return n; } } return new A().get(); }
console.log(f(2));
