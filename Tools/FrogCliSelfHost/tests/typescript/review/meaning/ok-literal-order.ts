interface Pair {
  a: number;
  b: number;
}
function say(name: string, n: number): number {
  console.log(name);
  return n;
}
const p: Pair = { b: say("b", 2), a: say("a", 1) };
console.log(p.a, p.b);
