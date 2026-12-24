function run() {
  function greet(name: string, mark: string = "!"): string { return name + mark; }
  console.log(greet("a"), greet("b", "?"));
}
run();
