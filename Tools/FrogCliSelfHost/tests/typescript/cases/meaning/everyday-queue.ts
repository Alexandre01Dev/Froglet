interface Job { id: number; needs: number[]; time: number; done?: boolean; note?: string | undefined }
const jobs: Job[] = [
  { id: 1, needs: [], time: 3 }, { id: 2, needs: [1], time: 2, note: "slow" }, { id: 3, needs: [1, 2], time: 0.5 },
  { id: 4, needs: [9], time: 1 }, { id: 5, needs: [3], time: 4, done: false },
];
const byId = (id: number): Job | undefined => {
  for (const job of jobs) if (job.id === id) return job;
  return undefined;
};
function ready(job: Job): boolean { return job.needs.filter((id) => !byId(id)?.done).length === 0; }
let clock = 0, round = 0;
const log: string[] = [];
do {
  let moved = false;
  for (let i = 0; i < jobs.length; i++) {
    const job = jobs[i];
    if (job.done || !ready(job)) continue;
    clock += job.time;
    job.done = moved = true;
    log.push(`${job.id}@${clock}${job.note ? " " + job.note : ""}`);
    if (log.length >= 10) break;
  }
  if (!moved) break;
} while (++round < 10);
console.log(log.join("; "), round, clock);
console.log(jobs.filter((j) => !j.done).map((j) => j.id + " waits for " + j.needs.filter((n) => !byId(n)?.done).join("/")).join());
const count = { plain: 0, slow: 0 };
for (const job of jobs) {
  const time = job.time, note = job.note;
  if ((note ?? "plain") === "plain") count.plain += time; else count.slow += time;
}
console.log(count.plain, count.slow);
const grid: number[][] = [];
for (let y = 0; y < 3; y++) { grid.push([]); for (let x = 0; x < 4; x++) grid[y].push(x * y); }
grid[1][2] += 10; grid[2][3]--; grid[0][0] ||= 7; grid[2].push(...grid[1]);
console.log(grid.map((row) => row.join(" ")).join("|"), grid[2].length, grid[5]?.[0], grid[0]?.[9] ?? "past");
let best: Job | undefined;
for (const job of jobs) if (!best || job.time > best.time) best = job;
console.log(best?.id, best!.time, best?.needs[0], best?.needs[3]);
const sorted: Job[] = [...jobs];
for (let i = 1; i < sorted.length; i++) {
  const job = sorted[i];
  let at = i;
  while (at > 0 && (job.time - sorted[at - 1].time || sorted[at - 1].id - job.id) > 0) { sorted[at] = sorted[at - 1]; at--; }
  sorted[at] = job;
}
console.log(sorted.map((j) => j.id).join(""), jobs[0].id, Math.max(...jobs.map((j) => j.time)));
const none: number[] = [];
console.log(Math.max(...none), Math.min(...none, 3, ...[9, 2]), Math.min(4, ...none), Math.max(1, NaN, ...[5]));
