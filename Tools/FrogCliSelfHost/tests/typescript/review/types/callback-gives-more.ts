function each(xs: number[], f: (x: number) => void) { for (const x of xs) f(x); }
function show(x: number): number { console.log(x); return x; }
each([1, 2], show);
