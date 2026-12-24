function run(handler: ((n: number) => number) | undefined) {
  console.log(handler?.(5));
}
run((n) => n + 1);
run(undefined);
