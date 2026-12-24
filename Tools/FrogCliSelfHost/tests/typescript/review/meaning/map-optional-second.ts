function scale(x: number, by?: number): number {
  return x * 10 + (by ?? 7);
}
console.log([1, 2].map(scale).join());
