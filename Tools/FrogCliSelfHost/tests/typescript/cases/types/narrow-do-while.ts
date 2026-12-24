interface Item { name: string; next?: Item; }
const all: Item = { name: "a", next: { name: "b", next: { name: "c" } } };
let last: Item | undefined = all;
do { last = last.next; } while (last !== undefined && last.next !== undefined);
console.log(last === undefined ? "gone" : last.name);
function count(from: Item | undefined): number {
  let n = 0;
  if (from === undefined) return n;
  do { n++; from = from.next; } while (from !== undefined);
  return n;
}
console.log(count(all), count(undefined));
