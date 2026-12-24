function f(x: string | null = "a"): string { return x === null ? "null" : x; }
console.log(f(), f(null));
