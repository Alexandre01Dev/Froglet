function both(a: boolean, b: boolean): string { return `${a} ${b}`; }
const a = 1, b = 2, c = 3, d = 4;
console.log(both(a < b, c > d), both(a < b, c >= d), both(a<b,c>-1), both(a < b, c > +d));
console.log(a < b && c > d, a < b || c > d, (a < b) === (c > d), a < b ? c : d);
const xs = [a < b, c > d];
console.log(xs.length, a<b, c>d);
if (a < b && c < d) { console.log("both"); }
