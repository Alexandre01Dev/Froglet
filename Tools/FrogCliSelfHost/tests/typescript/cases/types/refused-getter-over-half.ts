class A { #n = 1; get n() { return this.#n; } set n(v: number) { this.#n = v; } }
class B extends A { get n() { return 5; } }
console.log(new B().n);
