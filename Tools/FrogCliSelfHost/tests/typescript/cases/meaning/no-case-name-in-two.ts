function f(n: number): number {
  switch (n) {
    case 1: const x = 5; return x;
    default: return typeof x === "undefined" ? 0 : 1;
  }
}
console.log(f(1));
