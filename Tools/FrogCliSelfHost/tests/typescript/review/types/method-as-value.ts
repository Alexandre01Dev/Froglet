class Counter {
  n = 1;
  tick(): number { return 5; }
}
const counter = new Counter();
const tick = counter.tick;
console.log(tick());
