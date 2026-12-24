class Counter {
  static made = 0;
  static next(): number { Counter.made += 1; return Counter.made; }
}
Counter.next();
console.log(Counter.next(), Counter.made);
