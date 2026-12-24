class Point { x: number; y: number; constructor(x = 0, y = x) { this.x = x; this.y = y; } equals(other: Point) { return this.x === other.x && this.y === other.y; } toString() { return "(" + this.x + "," + this.y + ")"; } }
class Path {
  points: Point[] = [new Point()];
  last = this.points[0];
  to(x: number, y?: number): Path { this.last = y === undefined ? new Point(x) : new Point(x, y); this.points.push(this.last); return this; }
  get length() { return this.points.length; }
  text() { return this.points.map((one) => one.toString()).join(""); }
}
const path = new Path().to(1).to(2, 3);
console.log(path.text(), path.length, path.last.equals(new Point(2, 3)), path.points[0].equals(new Point(0, 1)));
class Node2 { value: string; next: Node2 | undefined; constructor(value: string, next?: Node2) { this.value = value; this.next = next; } }
let list: Node2 | undefined;
for (const word of ["a", "b", "c"]) list = new Node2(word, list);
let words = "";
for (let at = list; at !== undefined; at = at.next) words += at.value;
console.log(words, list?.next?.next?.value, list?.next?.next?.next?.value ?? "end");
function reverse(list: Node2 | undefined): Node2 | undefined { let before: Node2 | undefined; while (list) { const next: Node2 | undefined = list.next; list.next = before; before = list; list = next; } return before; }
const back = reverse(list);
console.log(back?.value, back?.next?.value, list?.next === undefined);
