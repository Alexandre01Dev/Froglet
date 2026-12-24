abstract class Shape {
  static_count = 0;
  constructor(protected readonly name: string) {}
  area(): number { return 0; }
  describe(): string { return `${this.name} of ${this.area()}`; }
  get isLarge(): boolean { return this.area() > 10; }
}
class Circle extends Shape {
  constructor(private r: number) { super("circle"); }
  area(): number { return Math.floor(3.14159 * this.r * this.r * 100) / 100; }
}
class Square extends Shape {
  side = 2;
  constructor(side?: number) { super("square"); if (side !== undefined) { this.side = side; } }
  area(): number { return this.side * this.side; }
  describe(): string { return super.describe() + "!"; }
}
const shapes: Shape[] = [new Circle(2), new Square(), new Square(4)];
for (const shape of shapes) console.log(shape.describe(), shape.isLarge);

interface Node2 { value: number; next?: Node2 }
function fromArray(values: number[]): Node2 | undefined {
  let head: Node2 | undefined;
  for (let i = values.length - 1; i >= 0; i--) head = { value: values[i], next: head };
  return head;
}
function sum(list: Node2 | undefined): number {
  let total = 0;
  let at = list;
  while (at !== undefined) { total += at.value; at = at.next; }
  return total;
}
console.log(sum(fromArray([1, 2, 3, 4.5])), sum(undefined));

const fib = (n: number): number => n < 2 ? n : fib(n - 1) + fib(n - 2);
const counter = () => { let n = 0; return () => { n += 1; return n; }; };
const next = counter();
next(); next();
console.log(fib(15), next(), counter()());

function classify(n: number): "neg" | "zero" | "pos" {
  if (n < 0) return "neg"; else if (n === 0) return "zero";
  return "pos";
}
console.log([-1, 0, 5].map(classify).join(), "Ab".toUpperCase() + "Cd".toLowerCase(), "abc".includes("b"), " x ".trim().length, "7".padStart(3, "0"));
let text = "";
for (let i = 0; i < 5; i++) { if (i === 3) continue; text += i; if (i === 4) break; }
console.log(text, 7 % 3, -7 % 3, 2 ** 10, 10 / 4, 1e3, 0x1f, 1_000_000 * 1_000_000 * 1_000_000 * 1_000_000);
