function run(): void {
  const x: number | undefined = 5;
  const loud = (x: string): string => x + "!";
  console.log(x, loud("a"));
}
run();
