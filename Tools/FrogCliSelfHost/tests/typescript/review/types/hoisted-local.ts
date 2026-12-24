function run() {
  console.log(twice(4));
  function twice(n: number): number { return n * 2; }
}
run();
