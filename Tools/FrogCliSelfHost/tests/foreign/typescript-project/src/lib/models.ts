import { stamp } from "./clock.js";
console.log("models runs only when a value of it is asked");
export interface Entry { id: number; label: string; tags?: string[] }
export type Level = "low" | "high";
export class Journal {
  private lines: string[] = [];
  write(line: string): void { this.lines.push(`${stamp()} ${line}`); }
  get size(): number { return this.lines.length; }
}
