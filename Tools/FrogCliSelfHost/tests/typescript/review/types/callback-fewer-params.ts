function apply(f: (a: number, b: number) => number): number { return f(1, 2); }
console.log(apply((a) => a + 1));
console.log(apply((a, b) => a + b));
