const xs = [1, 2, 3];
let total = 0;
for (let i = 0, n = xs.length; i < n; i++) total += xs[i];
for (const x of xs) { total += x; }
for (let i = 3; i > 0; i -= 1) { if (i === 2) continue; total += i; }
for (;;) { total += 1; if (total > 20) break; }
let k = 0;
while (k < 2) k += 1;
console.log(total, k);
