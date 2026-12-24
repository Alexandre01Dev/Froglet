function each(xs: number[], f: (x: number) => void) { for (const x of xs) f(x); }
function show(x: number | undefined): void { console.log(x ?? -1); }
each([1, 2], show);
