const xs = [1, undefined, 3];
let n = 0;
for (const x of xs) if (x === undefined) n += 1;
console.log(xs.length, n);
