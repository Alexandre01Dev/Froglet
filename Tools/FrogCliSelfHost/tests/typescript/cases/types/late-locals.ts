// A closure names what its function declares further down, and runs once it is there.
function count(to: number): string {
  const text = () => names.join(",") + suffix() + total;
  const suffix = (): string => (total > 2 ? "!" : "?");
  let total = 0;
  const names: string[] = [];
  for (let i = 0; i < to; i++) {
    const add = () => { total += step; names.push(label + i); };
    const step = 2;
    const label = "n";
    add();
  }
  return text();
}
console.log(count(1), count(2));
class Node3 {
  walk(): number {
    const visit = (depth: number): number => (depth === 0 ? base : visit(depth - 1) + 1);
    const base = 5;
    return visit(3);
  }
}
console.log(new Node3().walk());
const outer = () => inner + 1;
const inner = 41;
console.log(outer());
{
  const later = () => value * 2;
  let value = 4;
  value++;
  console.log(later());
}
