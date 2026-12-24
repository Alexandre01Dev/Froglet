class Tree {
  value: number; left?: Tree; right?: Tree; static nodes = 0;
  constructor(value: number) { this.value = value; Tree.nodes += 1; }
  add(value: number): Tree {
    if (value < this.value) { if (this.left === undefined) this.left = new Tree(value); else this.left.add(value); }
    else if (this.right) this.right.add(value);
    else this.right = new Tree(value);
    return this;
  }
  each(visit: (value: number, depth: number) => void, depth = 0): void {
    this.left?.each(visit, depth + 1);
    visit(this.value, depth);
    this.right?.each(visit, depth + 1);
  }
  get depth(): number { return 1 + Math.max(this.left === undefined ? 0 : this.left.depth, this.right?.depth ?? 0); }
}
const tree = new Tree(5).add(2).add(8).add(1).add(9);
let text = "";
tree.each((value, depth) => { text += value + "/" + depth + " "; });
console.log(text, tree.depth, Tree.nodes);
class Cart {
  lines: Line[] = [];
  first = new Line("free", 0);
  add(name: string, price: number) { this.lines.push(new Line(name, price)); return this; }
  total() { let sum = this.first.price; this.lines.forEach((line) => { sum += line.price; }); return sum; }
}
class Line { name: string; price: number; tax = this.rate() ; constructor(name: string, price: number) { this.name = name; this.price = price; } rate() { return 0.2; } }
console.log(new Cart().add("a", 1).add("b", 2).total(), new Cart().first.tax);
let order = "";
function mark(text: string): string { order += text; return text; }
class Base { a = mark("a"); constructor() { mark("B"); } }
class Sub extends Base { b = mark("b"); constructor() { super(); mark("S"); } }
class Third extends Sub { c = mark("c") + this.b; static s = mark("s"); }
new Third(); new Sub();
console.log(order, new Third().c, Third.s);
function even(n: number): boolean { return n === 0 ? true : odd(n - 1); }
function odd(n: number): boolean { return n === 0 ? false : even(n - 1); }
console.log(even(10), odd(7));
