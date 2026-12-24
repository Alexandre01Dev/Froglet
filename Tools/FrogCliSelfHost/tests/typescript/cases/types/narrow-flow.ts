interface Part { name?: string; next?: Part; n?: number }
let turns = 0;
function give(): string | undefined { turns += 1; return turns % 3 === 0 ? "third" + turns : undefined; }
function until(): string {
  let got: string | undefined;
  while (turns < 100) { if (got !== undefined) break; got = give(); }
  if (got === undefined) return "never";
  return got.toUpperCase();
}
console.log(until());
function both(a?: string, b?: string): string {
  if (!a || !b) return "missing " + (a ?? "a") + (b ?? "b");
  return a + b.length;
}
console.log(both(), both("x"), both("", "y"), both("x", "yy"));
function not(a: number | undefined, b: number | undefined): number {
  if (!(a === undefined || b === undefined)) return a * b;
  return a !== undefined ? a : b !== undefined ? b : -1;
}
console.log(not(2, 3), not(2, undefined), not(undefined, 3), not(undefined, undefined));
function loop(texts: (string | undefined)[]): string {
  let last: string | undefined = "start";
  let out = "";
  for (const text of texts) {
    if (last !== undefined) out += last.length;
    if (text === undefined) { last = undefined; continue; }
    last = text;
    out += last;
  }
  if (last !== undefined) out += "|" + last.toUpperCase();
  return out;
}
console.log(loop(["ab", undefined, "cde"]), loop([undefined]), loop([]));
function fields(part: Part): string {
  if (part.name !== undefined) {
    const old = part.name;
    part.name = undefined;
    if (part.name === undefined) part.name = old + "!";
  } else part.name = "new";
  part.n = (part.n ?? 0) + 1;
  part.n++;
  part.n *= 2;
  if (part.next !== undefined && part.next.n !== undefined) { part = part.next; return part.n === undefined ? "lost" : "next " + part.n; }
  return part.name + part.n;
}
const one: Part = { name: "one" }, two: Part = { next: { n: 5 } };
console.log(fields(one), fields(one), fields(two), two.name, two.n);
function nested(n: number | undefined): string {
  let text = "";
  for (let i = 0; i < 3; i++) {
    for (let j = 0; j < 2; j++) {
      if (n === undefined) { n = i * 10 + j; text += "set "; }
      if (j === 1) { if (n > 5) { n = undefined; break; } }
      else text += n + " ";
      n = n === undefined ? undefined : n + 1;
    }
  }
  return text + (n ?? "none".length);
}
console.log(nested(undefined), nested(4));
const maybe: number | undefined = turns > 1000 ? 1 : undefined;
const shown = maybe !== undefined && maybe > 0 ? "yes" : maybe === undefined ? "no" : "zero";
console.log(shown, (maybe ?? 7) + 1);
function pick(flag: boolean): string { let value: string | undefined; if (flag) { value = "a"; } else { value = "b"; } return value.toUpperCase(); }
console.log(pick(true) + pick(false));
