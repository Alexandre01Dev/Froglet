class Dial {
  held = 1;
  get value(): number { return this.held; }
  set value(n: number) { this.held = n * 2; }
}
const dial = new Dial();
dial.value = 5;
console.log(dial.value);
