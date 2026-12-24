for (let i = 0, j = 5; i < j; i++, j--) { if (i === 1) continue; console.log(i, j); }
const makers: (() => number)[] = [];
for (let i = 0; i < 6; i++) { makers.push(() => i * 10); i++; makers.push(() => i); if (i > 3) break; }
console.log(makers.map((f) => f()).join());
for (let i = 0, step = 1; i < 10; i += step) { step += 1; makers[0] = () => step + i; if (i % 2) continue; }
console.log(makers[0]());
let turns = 0;
for (let i = 0; i < 4; i++) {
  try { if (i === 1) continue; if (i === 3) break; turns += 10; } catch { turns = -1; } finally { turns++; }
  turns += 100;
}
console.log(turns);
function look(xs: number[]): string {
  for (const x of xs) {
    for (let k = 0; ; k++) {
      if (k > x) break;
      switch (x) {
        case 1: continue;
        case 2: if (k === 1) break; else continue;
        case 3: return "three at " + k;
        default: if (k < 2) continue; return "other " + x;
      }
      console.log("after", x, k);
    }
    try { if (x === 7) throw new Error("seven"); if (x === 2) continue; } finally { console.log("done", x); }
    console.log("end", x);
  }
  return "none";
}
console.log(look([1, 2, 3]), look([0]), look([]), look([5]));
let n = 3; while (n--) { if (n === 1) continue; console.log("n", n); } console.log(n);
let m = 0; do { m++; if (m === 2) continue; if (m === 5) break; console.log("m", m); } while (m < 9);
const stack = [1, 2, 3];
while (stack.length) { const top = stack[stack.length - 1]; stack.length--; if (top === 2) stack.push(9); if (top === 9) stack.length = 0; console.log("top", top); }
const fact = (k: number): number => (k <= 1 ? 1 : k * fact(k - 1));
function outer(): number { const even = (k: number): boolean => (k === 0 ? true : odd(k - 1)); function odd(k: number): boolean { return k === 0 ? false : !even(k); } return (even(4) ? 1 : 0) + (odd(4) ? 10 : 0) + fact(5); }
console.log(outer());
function search(rows: number[][], wanted: number): string {
  let y = 0;
  for (const row of rows) { let x = 0; for (const cell of row) { if (cell === wanted) return `${x},${y}`; x++; } y++; }
  return "-";
}
console.log(search([[1, 2], [3, 4]], 3), search([[1]], 9));
if (turns) { let turns = "inner"; console.log(turns); { let turns = 5; turns++; console.log(turns); } }
for (;;) { if (++turns > 250) break; }
console.log(turns);
function odd2(x: number): string { if (x % 2) { return "odd"; } else if (x > 10) return "big"; else { switch (true) { case x > 5: return "some"; default: return "few"; } } }
console.log(odd2(3), odd2(12), odd2(6), odd2(2));
