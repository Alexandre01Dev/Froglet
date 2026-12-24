function run(): string {
  const start = () => finish();
  const finish = () => "finished";
  return start();
}
console.log(run());
