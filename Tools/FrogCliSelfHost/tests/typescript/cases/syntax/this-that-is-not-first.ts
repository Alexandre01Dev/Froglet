function f(a: number, this: void): number { return a; }
console.log(f(1));