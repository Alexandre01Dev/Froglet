class Thermo {
  private c = 0;
  log: string[] = [];
  get fahrenheit(): number { return this.c * 9 / 5 + 32; }
  set fahrenheit(value: number) { this.c = (value - 32) * 5 / 9; this.log.push("f" + value); }
  get celsius() { return this.c; }
  set celsius(value: number) { this.c = value; this.log.push("c" + value); }
  set note(text: string) { this.log.push(text); }
  warm(by: number) { this.celsius += by; return this.celsius; }
}
class Loud extends Thermo {
  get celsius() { return super.celsius + 1000; }
  set celsius(value: number) { this.note = "set " + value; }
}
const one = new Thermo();
one.fahrenheit = 212;
console.log(one.celsius, one.warm(5));
one.celsius++;
one.celsius *= 2;
one.note = "done";
console.log(one.celsius, one.fahrenheit, one.log.join(" "));
for (let i = 0; i < 2; i++) one.celsius -= i;
[1, 2].forEach((n) => { one.celsius += n; });
console.log(one.celsius);
const loud: Thermo = new Loud();
loud.celsius = 3;
console.log(loud.celsius, loud.log.join(" "));
