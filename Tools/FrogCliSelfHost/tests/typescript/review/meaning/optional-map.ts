function twice(xs?: number[]): string {
  return xs?.map((x) => x * 2).join() ?? "none";
}
console.log(twice([1, 2]), twice());
