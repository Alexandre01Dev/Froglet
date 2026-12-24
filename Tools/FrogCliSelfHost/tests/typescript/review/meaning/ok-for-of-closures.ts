const all: (() => number)[] = [];
for (const x of [1, 2, 3]) {
  let y = x * 10;
  all.push(() => y + x);
  y += 1;
}
for (const f of all) console.log(f());
