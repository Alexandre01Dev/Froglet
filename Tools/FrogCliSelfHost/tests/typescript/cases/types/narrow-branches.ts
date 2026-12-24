interface Item { name: string; next?: Item; price?: number; }
function find(all: Item[], name: string): Item | undefined {
  let found: Item | undefined;
  for (const one of all) if (one.name === name) found = one;
  return found;
}
const all: Item[] = [{ name: "a", price: 2 }, { name: "b" }];
all[0].next = all[1];
function price(name: string): number {
  let it = find(all, name);
  if (it === undefined) it = all[0];
  let cost: number | undefined;
  if (it.price === undefined) cost = 1; else cost = it.price;
  if (cost > 1) { cost = undefined; } else { cost += 5; }
  if (cost !== undefined) cost *= 2;
  return cost ?? -1;
}
console.log(price("a"), price("b"), price("z"));
function chain(it: Item | undefined): string {
  let text = "";
  while (it !== undefined) { text += it.name; it = it.next; }
  if (it === undefined) text += ".";
  return text;
}
console.log(chain(all[0]), chain(undefined));
for (let it: Item | undefined = all[0]; it; it = it.next) console.log(it.name);
function same(one: string | undefined, two: string): string {
  if (one === two) return one.toUpperCase();
  if (one) return one + two;
  return undefined === one ? "none" : "empty";
}
console.log(same("x", "x"), same("x", "y"), same(undefined, "y"), same("", "y"));
let top: string | undefined = same("q", "r");
if (top !== undefined) { top = undefined; }
console.log(top ?? "unset");
if (top === undefined) { top = "set"; }
console.log(top.length);
