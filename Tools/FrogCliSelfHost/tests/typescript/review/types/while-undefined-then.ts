let tries = 0;
function next(): string | undefined { tries += 1; return tries === 3 ? "found" : undefined; }
let got = next();
while (got === undefined) got = next();
console.log(got.toUpperCase());
