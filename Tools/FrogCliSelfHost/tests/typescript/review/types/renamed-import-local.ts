import { total as sum } from "./lib/sums.ts";
function report(xs: number[]): string {
  const total = "total: ";
  return total + sum(xs);
}
console.log(report([1, 2, 3]));
