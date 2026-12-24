class C { n = 1; get(): number { return this.n; } }
const c = new C();
const g = c.get;
console.log(g === undefined);
