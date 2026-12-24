class A { #n = 1; get n() { return this.#n; } set n(v: number) { this.#n = v > 5 ? 5 : v; } }
const a = new A();
const b = (a.n = 9);
console.log(a.n, b);
