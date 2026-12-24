import { left } from "./barrel.ts";
export function right(n: number): string { return n === 0 ? "right" : left(n - 1); }
