export function total(xs: number[]): number {
  let n = 0;
  for (const x of xs) n += x;
  return n;
}
