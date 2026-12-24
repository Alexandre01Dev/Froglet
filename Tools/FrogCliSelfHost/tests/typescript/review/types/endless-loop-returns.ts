function firstSquareOver(limit: number): number {
  let n = 1;
  while (true) {
    if (n * n > limit) return n;
    n += 1;
  }
}
console.log(firstSquareOver(50));
