function most(xs: number[]): number {
  let max = 0;
  for (const x of xs) max = Math.max(max, x);
  return max;
}
console.log(most([3, 9, 4]));
