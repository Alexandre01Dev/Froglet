type Size = "small" | "big";
interface Size2 { size: Size; }
const Size = "a value";
function f(f: number): number { return f + 1; }
function g(n: number) { const f = (x: number) => x * n; return f(2); }
function h() { let total = 0; { let total = 5; total++; if (total > 5) { const total = "in"; console.log(total); } console.log(total); } return total; }
const describe = (size: Size): string => size === "small" ? "S" : "B";
const list: Size2[] = [{ size: "small" }, { size: "big" }];
console.log(f(1), g(4), h(), Size, list.map((one) => describe(one.size)).join(""));
function outer(value: string | undefined) {
  if (value === undefined) return "nothing";
  const inner = () => value.length;
  for (const value of ["x", "yy"]) console.log(value.length, inner());
  { const value: string | undefined = undefined; console.log(value === undefined); }
  return value + inner();
}
console.log(outer("abc"), outer(undefined));
class Item {
  size = 1;
  grow(size = 2) { const total = this.size + size; this.size = total; const grow = total * 2; return grow; }
}
const item = new Item();
console.log(item.grow(), item.grow(5), item.size);
let level: Size = "small";
const raise = () => { level = "big"; };
raise();
const now: Size = level;
console.log(now, describe(level));
function count(xs: (number | undefined)[]) {
  let n = 0;
  for (const x of xs) { if (x === undefined) continue; if (x < 0) break; n += x; }
  return n;
}
console.log(count([1, undefined, 2, -1, 5]));
if (true) { function local() { return "block"; } console.log(local()); }
const pick = (ok: boolean) => { if (ok) { const a = 1; return a; } else { const a = 2; return a * 10; } };
console.log(pick(true) + pick(false));
let a = 1, b = a + 1, c = b * 2;
{ let a = c, b = a + 1; c = b; }
console.log(a, b, c);
