function* one() { yield 1; }
for (const x of one()) console.log(x);
