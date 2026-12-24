// A graph walked in several ways: local functions, closures in loops, arrays that grow while they are walked.
class Spot { name: string; next: Spot[] = []; seen = false; cost: number | null = null; constructor(name: string) { this.name = name; } }
const spots: Spot[] = ["a", "b", "c", "d", "e"].map((name) => new Spot(name));
const find = (name: string): Spot => { for (const spot of spots) if (spot.name === name) return spot; throw new Error("no " + name); };
function link(from: string, to: string[]): void { to.forEach((name) => find(from).next.push(find(name))); }
link("a", ["b", "c"]); link("b", ["d"]); link("c", ["d", "e"]); link("d", ["a"]);
function wide(start: Spot): string[] {
  const queue = [start], names: string[] = [];
  for (const spot of queue) {
    if (spot.seen) continue;
    spot.seen = true;
    names.push(spot.name);
    for (const one of spot.next) if (!one.seen) queue.push(one);
  }
  for (const spot of spots) spot.seen = false;
  return names;
}
function deep(start: Spot): string {
  let text = "", depth = 0, most = 0;
  function enter(spot: Spot): void {
    if (spot.seen) return leave(spot, "*");
    spot.seen = true;
    depth++;
    most = Math.max(most, depth);
    text += spot.name;
    spot.next.forEach(enter2);
    leave(spot);
    depth--;
  }
  function enter2(spot: Spot): void { text += ">"; enter(spot); }
  function leave(spot: Spot, mark = "."): void { text += mark; if (mark === "*") text += spot.name; }
  enter(start);
  return `${text} ${most}`;
}
console.log(wide(spots[0]).join(""), deep(find("c")));
const costs = (from: Spot): void => {
  from.cost = 0;
  let changed: boolean;
  do {
    changed = false;
    for (const spot of spots) {
      if (spot.cost === null) continue;
      for (let i = 0; i < spot.next.length; i++) {
        const one = spot.next[i], cost = spot.cost + i + 1;
        if (one.cost === null || cost < one.cost) { one.cost = cost; changed = true; }
      }
    }
  } while (changed);
};
costs(spots[1]);
console.log(spots.map((s) => `${s.name}=${s.cost}`).join(" "));
const later: (() => string)[] = [];
for (let i = 0, n = spots.length; i < n; i += 2) later.push(() => spots[i].name + i);
console.log(later.map((f) => f()).join());
try { find("z"); } catch (e: any) { console.log(e.message); }
const grid: number[][] = [];
for (let y = 0; y < 3; y++) { grid.push([]); for (let x = 0; x < 3; x++) grid[y][x] = x * y; }
grid[2][2]++; grid[1][0] += 5; grid[0][1] = grid[0][2] = 9;
console.log(grid.map((row) => row.join(" ")).join("|"), grid[2]?.[2], grid[5]?.[0], grid[1].length);
let spin = 12, steps = 0;
while (spin !== 1) { spin = spin % 2 === 0 ? spin / 2 : 3 * spin + 1; if (++steps > 100) break; }
console.log(steps, spin);
