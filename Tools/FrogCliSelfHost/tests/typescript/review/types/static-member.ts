class Counter {
  static made = 0;
  static create(): Counter { Counter.made += 1; return new Counter(); }
  value = 1;
}
const one = Counter.create();
console.log(Counter.made, one.value);
