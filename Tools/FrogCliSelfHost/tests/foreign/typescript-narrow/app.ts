// Three narrowings that TypeScript makes and every project has.
class Node2 { constructor(public value: number, public next: Node2 | undefined) {} }
function sum(list: Node2 | undefined): number {
  let total = 0;
  let at = list;
  while (at !== undefined) { total += at.value; at = at.next; }
  return total;
}
function each(xs: number[], f: (x: number) => void) { for (const x of xs) f(x); }
function count(limit: number | undefined, xs: number[]): number {
  const most = limit;
  let n = 0;
  each(xs, (x) => { if (most !== undefined && x < most) n += 1; });
  return n;
}
function last(node: Node2): number {
  if (node.next !== undefined && node.next.next !== undefined) return node.next.next.value;
  return node.value;
}
console.log(sum(new Node2(1, new Node2(2, undefined))), count(3, [1, 2, 5]), last(new Node2(1, new Node2(2, new Node2(9, undefined)))));
