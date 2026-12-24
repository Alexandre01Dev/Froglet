import { first, names } from "./first.ts";
export function second(n: number): string { names.push("s" + n); return n <= 0 ? "END" : "s" + first(n - 1); }
console.log("second");
