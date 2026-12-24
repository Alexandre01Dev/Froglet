function run(f?: (n: number) => number): void {
  console.log(f?.(2));
}
run((n) => n + 1);
run();
