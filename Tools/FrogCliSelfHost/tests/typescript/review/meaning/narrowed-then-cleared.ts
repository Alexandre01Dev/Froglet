function run(): void {
  let x: number | undefined = 5;
  const clear = (): void => {
    x = undefined;
  };
  clear();
  console.log(x);
}
run();
