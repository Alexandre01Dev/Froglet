class Counter {
  static #count = 0;
  static made = 10;
  id: number;
  constructor() { this.id = ++Counter.made; }
  static next(): number { return ++Counter.#count; }
  static old(): number { return this.#count++; }
}
console.log(Counter.next(), Counter.old(), Counter.old(), Counter.next(), new Counter().id, (Counter.made += 5), Counter.made);
