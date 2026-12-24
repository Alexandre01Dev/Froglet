function start(x: number | undefined): number {
  if (x === undefined) x = 1;
  return x + 1;
}
console.log(start(undefined), start(5));
