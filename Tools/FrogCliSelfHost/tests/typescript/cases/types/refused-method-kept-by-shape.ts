interface Op { run(n: number): number }
class Add { run(n: number) { return n + 1; } }
const op: Op = new Add();
const run = op.run;
console.log(run(1));
