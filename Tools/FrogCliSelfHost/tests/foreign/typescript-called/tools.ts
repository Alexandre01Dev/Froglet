/** What a person is called, and how old. */
export interface Person {
  name: string;
  age: number;
  email?: string;
}
export type Mood = "happy" | "sad";

/**
 * Says hello.
 * @param p who is greeted
 */
export function greet(p: Person, mood: Mood = "happy"): string {
  return `${mood === "happy" ? "Hello" : "Oh"}, ${p.name}${p.email ? " <" + p.email + ">" : ""}!`;
}

export class Counter {
  private n = 0;
  constructor(readonly step: number) {}
  /** Counts once more. */
  next(): number { this.n += this.step; return this.n; }
  get total(): number { return this.n; }
}

export function twice(f: (x: number) => number, x: number): number { return f(f(x)); }
export function firstLong(names: string[], length = 3): string | undefined {
  for (const name of names) if (name.length > length) return name;
  return undefined;
}
export function on(event: string): string { return "on " + event; }
export const VERSION = "1.2";
export const LIMIT = 10;
export const defaults: Person = { name: "nobody", age: 0 };
export default function sum(values: number[]): number { return values.reduce((a, b) => a + b, 0); }
console.log("tools.ts runs, once");
