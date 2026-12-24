const print = "p", str = 1, math = [2], js = { js: 3 }, List = "l", fun = true, init = "i", match = 2, on = 1;
console.log(print, str, math[0], js.js, List, fun, init, match, on);
function when(is: number, struct?: string): string { return struct ?? `${is}`; }
console.log(when(1), when(1, "s"), when(1, undefined));
class Shape { area(): number { return 1; } } class Circle extends Shape { r = 2; area(): number { return this.r * 3; } }
const a = new Shape(), b = new Circle(); const same: Shape = b, all: Shape[] = [a, b];
console.log(a === b, same === b, all.includes(b), all[1] === b, all.includes(new Shape()), all[7] === undefined);
const xs = [5, 6];
console.log(xs[-1], xs[1.5], xs[2], xs[1], xs[-1] ?? "none", xs[0 / 0] || "nan", xs[9] === xs[8]);
function limits(low?: number, high?: number): string {
  if (!low || !high) return `open ${low} ${high}`;
  const wide = high - low > 5 && low !== undefined && low > 1;
  return low < high ? (wide ? "wide" : "small") : low === high ? "one" : "none";
}
console.log(limits(), limits(1), limits(0, 4), limits(2, 9), limits(1, 9), limits(3, 3), limits(4, 3));
function deep(p?: { q?: { r: number | null } }): string {
  if (!p || !p.q) return "no q"; if (p.q.r === null) return "null r"; return "r" + (p.q.r + 1);
}
console.log(deep(), deep({}), deep({ q: { r: null } }), deep({ q: { r: 0 } }));
let later: string; let maybe: number | undefined;
if (xs.length > 1) later = "two"; else later = "few";
const set = (): void => { maybe = 4; };
console.log(later, maybe); set(); console.log(maybe, (maybe ?? 0) + 1);
if (maybe !== undefined) { set(); console.log(maybe + 1); }
let grown = maybe || 5; grown = grown || 7; console.log(grown);
function keep(x?: number): number { x = x || 5; return x + 1; }
console.log(keep(), keep(0), keep(2));
const flags = [true, false, true].filter((f) => f).length, text = "a" + 1 + true + null + undefined + -0 + 1e21;
console.log(flags, text, "x" + xs[5], `${`in ${xs[0]}`}!`, xs[0] === 5 ? "one" : "no");
console.log(!0, !"", !"a", !xs, !xs[3], !!xs[0], !undefined);
