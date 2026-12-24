// `continue` takes the step of its own loop, whatever the body calls its variables.
function odd(limit: number): number[] {
  const kept: number[] = [];
  for (let i = 0; i < limit; i++) {
    if (i % 2 === 0) continue;
    kept.push(i);
  }
  return kept;
}
console.log(odd(8).join(","));
for (let i = 0, j = 10; i < j; i += 2, j--) {
  const step = i + j;
  if (step % 3 === 0) { const i = "hidden"; console.log(i, step); continue; }
  console.log("seen", i, j);
}
let w = 0;
while (w < 6) {
  w++;
  if (w === 2 || w === 4) continue;
  console.log("while", w);
}
let d = 0;
do {
  d++;
  if (d === 2) continue;
  console.log("do", d);
  if (d > 6) break;
} while (d < 4);
do { console.log("once"); } while (false);
let turns = 0;
do {
  if (++turns > 3) break;
} while (true);
console.log("turns", turns);
for (const name of ["a", "b", "c"]) {
  if (name === "b") continue;
  for (let k = 0; k < 3; k++) {
    if (k === 1) continue;
    console.log(name + k);
  }
}
let n = 0;
for (;;) {
  n += 1;
  if (n < 5) continue;
  break;
}
console.log(n);
class Counter {
  total = 0;
  add(xs: number[]): number {
    for (let i = 0; i < xs.length; i++) {
      if (xs[i] < 0) continue;
      this.total += xs[i];
    }
    return this.total;
  }
}
console.log(new Counter().add([1, -5, 3, -2, 4]));
const run = (limit: number): string => {
  let out = "";
  for (let i = 0; i < limit; ++i) { if (i === 1) { continue; } out += i; }
  return out;
};
console.log(run(4));
