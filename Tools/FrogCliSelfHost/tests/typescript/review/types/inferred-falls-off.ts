function firstOver(xs: number[], limit: number) {
  for (const x of xs) if (x > limit) return x;
}
console.log(firstOver([1, 5], 3));
const none = firstOver([1, 2], 3);
console.log(none);
console.log(none === undefined);
