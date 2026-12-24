function area(points: { x: number; y: number }[]): number {
  let total = 0;
  for (let i = 0; i < points.length; i++) { const a = points[i], b = points[(i + 1) % points.length]; total += a.x * b.y - b.x * a.y; }
  return Math.abs(total) / 2;
}
class P { x: number; y: number; constructor(x: number, y: number) { this.x = x; this.y = y; } plus(o: { x: number; y: number }) { return new P(this.x + o.x, this.y + o.y); } }
console.log(area([{ x: 0, y: 0 }, { x: 4, y: 0 }, { x: 4, y: 3 }]), area([new P(0, 0), new P(1, 0), new P(1, 1), new P(0, 1)]));
console.log(new P(1, 2).plus({ x: 1, y: 1 }).plus(new P(5, 5)).y);
function bounds(items: number[]) { let low = items[0], high = items[0]; for (const it of items) { if (it < low) low = it; if (it > high) high = it; } return { low, high }; }
const b = bounds([3, 1, 2]);
console.log(b.low, b.high, bounds([9]).high);
type Tree = { value: number; left?: Tree; right?: Tree };
function insert(tree: Tree | undefined, value: number): Tree {
  if (tree === undefined) return { value };
  if (value < tree.value) tree.left = insert(tree.left, value); else tree.right = insert(tree.right, value);
  return tree;
}
function walk(tree: Tree | undefined, out: number[]): number[] { if (tree) { walk(tree.left, out); out.push(tree.value); walk(tree.right, out); } return out; }
let root: Tree | undefined = undefined;
for (const v of [5, 2, 8, 1, 9]) root = insert(root, v);
console.log(walk(root, []).join(" "));
interface State { count: number; last?: { at: number; by: string } }
const state: State = { count: 0 };
function hit(by: string): void { state.count += 1; state.last = { at: state.count, by }; }
hit("a"); hit("b");
console.log(state.count, state.last?.by, state.last === undefined ? 0 : state.last.at);
