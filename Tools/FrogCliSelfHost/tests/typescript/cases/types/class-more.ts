abstract class Expr {
  abstract value(): number;
  abstract readonly rank: number;
  text(): string { return "?"; }
  wrap(over: number): string { return this.rank < over ? "(" + this.text() + ")" : this.text(); }
  static of(n: number): Num { return new Num(n); }
}
class Num extends Expr { rank = 9; private n: number; constructor(n: number) { super(); this.n = n; } value() { return this.n; } text() { return "" + this.n; } }
class Bin extends Expr {
  op: "+" | "*"; left: Expr; right: Expr;
  constructor(op: "+" | "*", left: Expr, right: Expr) { super(); this.op = op; this.rank = op === "+" ? 1 : 2; this.left = left; this.right = right; }
  rank = 0;
  value(): number { const a = this.left.value(), b = this.right.value(); return this.op === "+" ? a + b : a * b; }
  text() { return this.left.wrap(this.rank) + this.op + this.right.wrap(this.rank); }
}
class Shared { static cache: string[] = []; static hits = 0; static readonly empty = new Shared("");
  text: string; constructor(text: string) { this.text = text; }
  static get(text: string): string { for (const one of Shared.cache) if (one === text) { Shared.hits += 1; return one + "*"; } Shared.cache.push(text); return text; }
}
const tree = new Bin("*", new Bin("+", Expr.of(1), Expr.of(2)), new Bin("*", Expr.of(3), new Num(4)));
console.log(tree.text(), tree.value(), tree.left.rank, tree.rank);
console.log(Shared.get("a"), Shared.get("a"), Shared.get("b"), Shared.hits, Shared.cache.length, Shared.empty.text === "");
class Matrix {
  private readonly cells: number[];
  readonly size: number;
  constructor(size: number, fill: (row: number, column: number) => number) {
    this.size = size;
    const cells: number[] = [];
    for (let r = 0; r < size; r++) for (let c = 0; c < size; c++) cells.push(fill(r, c));
    this.cells = cells;
  }
  at(r: number, c: number): number { return this.cells[r * this.size + c]; }
  times(other: Matrix): Matrix {
    return new Matrix(this.size, (r, c) => { let sum = 0; for (let k = 0; k < this.size; k++) sum += this.at(r, k) * other.at(k, c); return sum; });
  }
  get trace() { let sum = 0; for (let i = 0; i < this.size; i++) sum += this.at(i, i); return sum; }
}
const one = new Matrix(3, (r, c) => r === c ? 1 : 0), two = new Matrix(3, (r, c) => r + c);
console.log(two.times(one).trace, two.times(two).at(2, 2), one.at(0, 1));
class Chain { private steps: string[] = []; add(step: string): this { this.steps.push(step); return this; } done() { return this.steps.join(">"); } }
console.log(new Chain().add("a").add("b").done());
class Loud extends Chain { add(step: string): this { return super.add(step + "!"); } more() { return this.add("more").add("end"); } }
const loud = new Loud();
loud.add("s");
new Loud().more();
console.log(loud.add("x") === loud, loud.more().done(), new Chain().add("z").done());
interface Builder { set(to: number): this; total: number }
class Sum implements Builder { total = 0; set(to: number) { this.total += to; return this; } }
const builder: Builder = new Sum();
console.log(builder.set(2).set(3).total);
