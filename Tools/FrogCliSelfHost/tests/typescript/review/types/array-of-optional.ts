function count(xs: (number | undefined)[]): number {
  let n = 0;
  for (const x of xs) if (x !== undefined) n += 1;
  return n;
}
const all: number[] = [1, 2];
console.log(count(all));
