function last(xs: number[]): number {
  for (var i = 0; i < xs.length; i++) {
    if (xs[i] === 0) break;
  }
  return i;
}
console.log(last([4, 5, 0, 6]));
