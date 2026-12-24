function firstOver(limit: number): number {
  let n = 1;
  while (true) {
    if (n > limit) return n;
    n *= 2;
  }
}
console.log(firstOver(10));
