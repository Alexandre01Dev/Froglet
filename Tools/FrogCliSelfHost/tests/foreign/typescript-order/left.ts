import { tick } from "./deep/index.ts";
import { isOdd } from "./right.ts";
console.log("left runs", tick());
export function left(): string { return "L" + isOdd(3); }
export function isEven(n: number): boolean { return n === 0 ? true : isOdd(n - 1); }
