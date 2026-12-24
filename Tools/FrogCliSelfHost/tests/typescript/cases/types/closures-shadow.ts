const name = "global";
let count = 1;
function show(): string {
  const before = () => name + count;
  const name = "local";
  let text = before();
  for (let count = 0; count < 2; count++) {
    if (count === 1) { const count = "inner"; text += count; continue; }
    const name = "loop" + count;
    text += name;
  }
  for (const name of [1, 2]) { const count = name * 10; text += count; { const name = "deep"; text += name; } }
  return text + name + count;
}
console.log(show(), name, count);
const again = (name: string, by: number) => { const count = by; { const name = count; return name + 1; } };
console.log(again("abc", 3), again("abc", 1));
let tested: string | undefined = "x";
function other(tested: string | undefined): number { return tested === undefined ? 0 : tested.length; }
if (tested !== undefined) {
  console.log(tested.length, other(undefined));
  const inside = (tested: number | undefined) => tested ?? -1;
  console.log(inside(undefined));
}
