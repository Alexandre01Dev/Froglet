// Arrays, generics-free helpers and open types, with null and undefined.
interface Item { id: number; label: string; tags: string[]; parent?: Item; done: boolean | undefined }
interface Labeled { label: string }
interface Sized { size: number | null }
class Tile implements Labeled, Sized { label = "tile"; size: number | null = null; color?: string; set(n: number | null): void { this.size = n; } }
class Wide extends Tile { extra = 1; get double(): number { return (this.size ?? 0) * 2; } set double(v: number) { this.size = v / 2; } }
const items: Item[] = [];
function add(label: string, parent?: Item): Item { const one: Item = { id: items.length + 1, label, tags: [], parent, done: undefined }; items.push(one); return one; }
const root = add("root"); const kid = add("kid", root); add("grand", kid).tags.push("x", "y");
function depth(i: Item | undefined): number { let n = 0; let at = i; while (at) { n++; at = at.parent; } return n; }
console.log(items.map(depth).join("-"), items.map((i) => `${i.id}${i.label}${i.tags.length}`).join(";"));
const names: Labeled[] = [...items, new Tile(), { label: "lit" }];
console.log(names.map((n) => n.label).join(), names.length);
const sizes: Sized[] = [new Wide(), { size: 4 }, new Tile()];
sizes[0].size = 10; sizes[2].size = null;
let sum = 0; for (const s of sizes) { if (s.size !== null) { sum += s.size; } else { sum -= 1; } } console.log(sum);
const w = new Wide(); w.double = 9; w.double *= 2; console.log(w.size, w.double, w.color ?? "no color"); w.set(null); console.log(w.double, w.size === null);
let first: Labeled | undefined = names.length > 3 ? names[3] : undefined; console.log(first?.label, first ? "there" : "not");
first = undefined; console.log(first === undefined);
items[1].done ??= true; items[2].done = !items[1].done; console.log(items.map((i) => i.done === undefined ? "?" : i.done ? "y" : "n").join(""));
const grid: number[][] = [[1, 2], [3], []]; console.log(grid.map((r) => r.reduce((a, b) => a + b, 0)).join(), grid[2][0] ?? "none", grid[1]?.[0]);
const maybe: (number | null)[] = [1, null, 3]; let nulls = 0; for (const m of maybe) { if (m === null) nulls++; } console.log(nulls, maybe.length, maybe.includes(null), maybe[1] ?? -1);
function choose(k: number): Labeled { return k === 0 ? new Tile() : k === 1 ? items[0] : { label: "k" + k }; } console.log([0, 1, 2].map(choose).map((x) => x.label).join("/"));
const pairs = [{ k: "a", v: 1 }, { k: "b", v: 2 }]; const hit = pairs.filter((p) => p.v > 1)[0]; console.log(hit.k, hit.v);
let acc = ""; outer(); function outer(): void { for (const p of pairs) { inner(p.k); } function inner(s: string): void { acc += s; } } console.log(acc);
