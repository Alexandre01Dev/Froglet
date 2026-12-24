import { second } from "./second.ts";
export const names: string[] = [];
export function first(n: number): string { names.push("f" + n); return n <= 0 ? "end" : "f" + second(n - 1); }
console.log("first");
