import type { Entry, Level } from "./models.js";
import { Entry as Same } from "./models.js";
console.log("rank runs");
export function rank(entry: Entry, level: Level): number {
  const same: Same = entry;
  return level === "high" ? same.id * 10 : same.id;
}
