function run(n: number) {
  function even(n: number): boolean { return n === 0 ? true : odd(n - 1); }
  function odd(n: number): boolean { return n === 0 ? false : even(n - 1); }
  console.log(even(n), odd(n));
}
run(3);
