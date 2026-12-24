class Counter {
  count = 0;
  add(this: Counter, n: number): number { this.count += n; return this.count; }
  one(this: Counter): number { return this.add(1); }
}
function plain(this: void, a: number, b = 2): number { return a + b; }
const counter = new Counter();
console.log(counter.add(2), counter.one(), counter.count, plain(1), plain(1, 1));
