interface Node { kind: "num" | "op" | "neg"; value: number; op: string; left?: Node; right?: Node }
class Reader {
  private at = 0;
  private readonly marks: string[];
  steps: string[] = [];
  constructor(marks: string[]) { this.marks = marks; }
  private peek(): string { return this.marks[this.at] ?? ""; }
  private take(): string { const c = this.peek(); if (c) this.at++; return c; }
  private blanks(): void { while (this.peek() === " ") this.at++; }
  read(): Node {
    const node = this.sum();
    this.blanks();
    if (this.at < this.marks.length) throw new Error(`unexpected '${this.peek()}' at ${this.at}`);
    return node;
  }
  private sum(): Node {
    let left = this.product();
    for (; ;) {
      this.blanks();
      const op = this.peek();
      if (op !== "+" && op !== "-") return left;
      this.take();
      left = { kind: "op", value: 0, op, left, right: this.product() };
    }
  }
  private product(): Node {
    let left = this.unit();
    while (true) {
      this.blanks();
      switch (this.peek()) {
        case "*": case "/": case "%": {
          const op = this.take();
          this.steps.push(op);
          left = { kind: "op", value: 0, op, left, right: this.unit() };
          continue;
        }
        default: return left;
      }
    }
  }
  private unit(): Node {
    this.blanks();
    const c = this.take() || "the end";
    if (c === "(") {
      const inside = this.sum();
      this.blanks();
      if (this.take() !== ")") throw new Error("a ) is missing");
      return inside;
    }
    if (c === "-") return { kind: "neg", value: 0, op: "", left: this.unit() };
    if (!isDigit(c)) throw new Error("no number: " + c);
    let n = "0123456789".indexOf(c), scale = 0;
    while (isDigit(this.peek()) || this.peek() === ".") {
      const d = this.take();
      if (d === ".") { if (scale) throw new Error("two points"); scale = 1; continue; }
      n = n * 10 + "0123456789".indexOf(d);
      if (scale) scale *= 10;
    }
    return { kind: "num", value: scale ? n / scale : n, op: "" };
  }
}
function isDigit(c: string): boolean { return c.length === 1 && "0123456789".includes(c); }
function work(node?: Node): number {
  if (!node) return NaN;
  switch (node.kind) {
    case "num": return node.value;
    case "neg": return -work(node.left);
    default:
      const a = work(node.left), b = work(node.right);
      return node.op === "+" ? a + b : node.op === "-" ? a - b : node.op === "*" ? a * b : node.op === "/" ? a / b : a % b;
  }
}
const show = (n?: Node): string => !n ? "?" : n.kind === "num" ? `${n.value}` : n.kind === "neg" ? `-${show(n.left)}` : `(${show(n.left)}${n.op}${show(n.right)})`;
let right = 0, wrong = 0;
const texts: string[][] = [
  ["1", " ", "+", " ", "2", " ", "*", " ", "3"],
  ["(", "1", "+", "2", ")", "*", "3"],
  ["-", "4", " ", "/", " ", "8"],
  ["7", " ", "%", " ", "4", " ", "-", " ", "1", ".", "2", "5"],
  ["2", " ", "*", " ", "(", "3", " ", "+", " ", "4"],
  ["2", " ", "$", " ", "3"],
  [],
  ["1", ".", ".", "2"],
  ["1", "/", "0", " ", "-", " ", "1"],
  ["-", "-", "5"],
  ["0", ".", "1", "+", "0", ".", "2"],
];
for (const marks of texts) {
  const reader = new Reader(marks), text = marks.join("");
  try {
    const node = reader.read();
    console.log(show(node), "=", work(node), reader.steps.join("") || "-");
    right++;
  } catch (e) {
    wrong++;
    if (e instanceof Error) console.log("[" + text + "]", "->", e.message);
    if (text === "") continue;
  } finally {
    if ((right + wrong) % 5 === 0) console.log("..", right, wrong);
  }
}
