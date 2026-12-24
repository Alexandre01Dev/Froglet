interface Task { name: string; cost: number; after?: Task; run(log: string[]): void }
interface Ordered { before(other: Ordered): boolean; rank: number }
class Job implements Task, Ordered {
  static total = 0;
  after?: Task;
  done = false;
  rank: number;
  name: string;
  cost: number;
  constructor(name: string, cost: number, rank = Job.total) { this.name = name; this.cost = cost; this.rank = rank; Job.total += 1; }
  before(other: Ordered) { return this.rank < other.rank; }
  run(log: string[]) { this.after?.run(log); if (this.done) return; this.done = true; log.push(this.name); }
}
class Heap {
  private items: Job[] = [];
  push(job: Job) {
    this.items.push(job);
    let at = this.items.length - 1;
    while (at > 0) {
      const up = Math.floor((at - 1) / 2);
      if (!this.items[at].before(this.items[up])) break;
      const held = this.items[at]; this.items[at] = this.items[up]; this.items[up] = held;
      at = up;
    }
  }
  pop(): Job | undefined {
    if (this.items.length === 0) return undefined;
    let best = 0;
    for (let i = 1; i < this.items.length; i++) if (this.items[i].before(this.items[best])) best = i;
    const found = this.items[best];
    this.items = this.items.filter((one) => one !== found);
    return found;
  }
  get size() { return this.items.length; }
}
const heap = new Heap();
const jobs = [new Job("c", 3, 30), new Job("a", 1, 10), new Job("b", 2, 20), new Job("d", 4)];
for (const job of jobs) heap.push(job);
jobs[1].after = jobs[0];
const order: string[] = [];
let spent = 0;
let job = heap.pop();
while (job !== undefined) { job.run(order); spent += job.cost; job = heap.pop(); }
console.log(order.join(" "), spent, heap.size, heap.pop() === undefined, Job.total);
const loose: Task = { name: "loose", cost: 0, run: (log) => { log.push("loose!"); } };
const chain: Task[] = [loose, { name: "last", cost: 1, after: loose, run(log) { log.push("last"); } }];
chain.forEach((task) => { task.after?.run(order); task.run(order); });
console.log(order.filter((one) => one.length > 1).join(), chain.map((task) => task.after?.name ?? "-").join());
class Grid {
  cells: number[][] = [];
  constructor(rows: number, columns: number) { for (let r = 0; r < rows; r++) { const row: number[] = []; for (let c = 0; c < columns; c++) row.push(r * c); this.cells.push(row); } }
  at(r: number, c: number) { return this.cells[r][c]; }
  flip() { const out = new Grid(0, 0); for (let c = 0; c < this.cells[0].length; c++) out.cells.push(this.cells.map((row) => row[c])); return out; }
  toText() { return this.cells.map((row) => row.join(" ")).join("/"); }
}
const grid = new Grid(2, 3);
grid.cells[1][2] += 5;
console.log(grid.toText(), grid.flip().toText(), grid.at(1, 2));
