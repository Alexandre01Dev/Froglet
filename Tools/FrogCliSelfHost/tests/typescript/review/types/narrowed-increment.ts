function next(n?: number): number {
  if (n === undefined) return 0;
  n++;
  return n;
}
console.log(next(4), next());
