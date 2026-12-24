// An array walked by a function that changes it: JavaScript asks for its length once.
const xs = [1, 2, 3];
xs.forEach((x) => { if (xs.length < 9) xs.push(x * 10); });
console.log(xs.join());
const ys = [1, 2, 3];
console.log(ys.map((y) => { ys.push(y); return y + ys.length; }).join(), ys.length);
console.log(ys.filter((y) => { ys.push(0); return y > 1; }).join(), ys.length);
console.log(ys.reduce((sum, y) => { ys.push(y); return sum + y; }, 0), ys.length);
const order: string[] = [];
const out = [1, 2, 3].map((n) => { order.push("m" + n); return n; }).filter((n) => { order.push("f" + n); return n > 1; }).reduce((a, n) => { order.push("r" + n); return a + n; }, 0);
console.log(order.join(" "), out);
const short = [1, 2, 3, 4];
short.forEach((n) => { console.log(n); if (n === 2) short.length = 2; });
class Bag {
  items: string[] = [];
  addAll(more: string[]): this2 { more.forEach((m) => this.items.push(m)); return this.items.length; }
}
type this2 = number;
console.log(new Bag().addAll(["a", "b"]));
for (const x of xs) { if (xs.length < 14) xs.push(x); }
console.log(xs.length);
