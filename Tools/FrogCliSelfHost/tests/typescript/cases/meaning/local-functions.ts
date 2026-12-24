function outer(n: number): string {
  return show(n) + later();
  function show(k: number): string { return "<" + k + unit + ">"; }
  function later(): string { return "!"; }
}
var unit = "px";
console.log(outer(3));
function parity(n: number): string {
  const word = isEven(n) ? "even" : "odd";
  function isEven(k: number): boolean { return k === 0 ? true : isOdd(k - 1); }
  function isOdd(k: number): boolean { return k === 0 ? false : isEven(k - 1); }
  return word;
}
console.log(parity(4), parity(7));
function uses(): number {
  let base = 10;
  function up(by: number = 1, times?: number): number { base += by * (times ?? 1); return base; }
  up(); up(5); up(1, 3);
  return up(undefined, 2);
}
console.log(uses());
const greet = (name: string = "you", mark?: string): string => "hi " + name + (mark ?? ".");
console.log(greet(), greet("ann"), greet("bob", "!"), greet(undefined, "?"));
const untyped = (a = 2, b = "x") => b + a;
console.log(untyped(), untyped(3), untyped(3, "y"));
const calls = { count: 0 };
const each = (n: number, to: number[] = []): number[] => { calls.count++; to.push(n); return to; };
console.log(each(1).length, each(2).length, each(3, [1, 2]).length, calls.count);
function tree(depth: number): number {
  const walk = (d: number): number => d === 0 ? 1 : walk(d - 1) + walk(d - 1);
  return walk(depth);
}
console.log(tree(3));
class Shape {
  name: string;
  constructor(name: string = "shape", sides?: number) { this.name = name + (sides ?? ""); }
  label(pre: string = "a ", post?: string): string { const wrap = (s: string, by: string = "_"): string => by + s + by; return wrap(pre + this.name) + (post ?? ""); }
}
class Square extends Shape { }
console.log(new Shape().label(), new Square().label("the "), new Square("sq", 4).label(undefined, "!"));
const fact = (n: number): number => (n < 2 ? 1 : n * fact(n - 1));
console.log(fact(5));
function counter(): () => number { let c = 0; return () => ++c; }
const one = counter(), two = counter();
console.log(one(), one(), two());
const stop: () => void = (() => { let on = true; return () => { console.log(on); on = false; }; })();
stop(); stop();
{
  console.log(inBlock());
  function inBlock(): string { return "block"; }
}
