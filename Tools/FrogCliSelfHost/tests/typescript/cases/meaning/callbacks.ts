const xs = [5, 6, 7];
console.log(xs.map((x, i) => x * i).join(), xs.filter((x, i) => i !== 1).join(), xs.reduce((a, x, i) => a + x * i, 0));
xs.forEach((x, i) => console.log(i, x));
console.log(xs.map(() => "z").join(""), xs.reduce((a, b) => a + b), xs.reduce((a, b) => Math.max(a, b)));
const scale = (x: number, by?: number): number => x * (by ?? 10);
function shift(x: number, by: number = 100): number { return x + by; }
console.log(xs.map(scale).join(), xs.map(shift).join(), xs.map((x) => shift(x)).join());
console.log(xs.map(String1).join());
function String1(x: number): string { return "<" + x + ">"; }
let total = 0;
function add(x: number): number { total += x; return total; }
xs.forEach(add);
console.log(total);
xs.forEach((x) => { return add(x); });
console.log(total);
function twice(f: (n: number) => number): number { return f(f(3)); }
console.log(twice(() => 1), twice((n) => n + 1), twice((n) => scale(n)), twice((n) => shift(n)), twice(add));
function each(f: (n: number, name: string) => void): void { f(1, "a"); f(2, "b"); }
each(() => console.log("no value"));
each((n) => console.log(n));
each((n, name) => add(n));
each(add);
console.log(total);
interface Rule { name: string; test: (s: string) => boolean; done?: (n: number) => void }
const rules: Rule[] = [{ name: "any", test: () => true }, { name: "long", test: (s) => s.length > 2, done: (n) => total += n }];
for (const r of rules) { console.log(r.name, r.test("ab"), r.test("abc")); r.done?.(1000); }
console.log(total);
console.log(["a", "", "b"].filter((w) => w).join(), [0, 1, 2].filter((n) => n).length, [1, 2].filter((n) => n > 1 && "yes").join());
const words = ["b", "a"];
const by: ((s: string) => string)[] = [(s) => s, (s) => s + s, () => "k"];
console.log(by.map((f) => words.map(f).join("")).join(" "));
const pick = (up: boolean): ((n: number) => number) => up ? (n) => n + 1 : () => 0;
console.log(pick(true)(4), pick(false)(4));
let op: (a: number, b: number) => number = (a, b) => a + b;
console.log(op(2, 3)); op = (a) => -a; console.log(op(2, 3)); op = scale; console.log(op(2, 3));
const nested = [[1, 2], [3]].map((row) => row.map((n) => n * 2).join("")).join("/");
console.log(nested);
