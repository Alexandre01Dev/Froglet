import { right } from "./barrel.ts";
export function left(n: number): string { return n === 0 ? "left" : right(n - 1); }
