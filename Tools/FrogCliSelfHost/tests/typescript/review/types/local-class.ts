function run(): number {
  class Point { x = 1; }
  return new Point().x;
}
console.log(run());
