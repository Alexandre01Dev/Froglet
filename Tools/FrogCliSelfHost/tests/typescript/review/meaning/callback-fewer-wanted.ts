function run(f: (x: number) => number): number {
  return f(3);
}
console.log(run(() => 1));
