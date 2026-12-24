function best(xs: number[]): number {
  let top: number | undefined;
  for (const x of xs) {
    if (top === undefined) { top = x; } else { top += x; }
  }
  return top ?? 0;
}
console.log(best([1, 2, 3]), best([]));
