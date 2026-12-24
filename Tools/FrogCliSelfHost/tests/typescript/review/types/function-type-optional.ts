function run(f: (a: number, b?: number) => number) { console.log(f(1), f(1, 2)); }
run((a, b) => a + (b ?? 10));
