import { tick } from "./deep/index.ts";
import { isEven } from "./left.ts";
console.log("right runs", tick());
export function right(): string { return "R" + isEven(4); }
export function isOdd(n: number): boolean { return n === 0 ? false : isEven(n - 1); }
