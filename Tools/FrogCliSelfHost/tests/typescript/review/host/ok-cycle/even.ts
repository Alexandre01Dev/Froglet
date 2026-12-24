import { isOdd } from "./odd.ts";
console.log("even");
export function isEven(n: number): boolean { return n === 0 ? true : isOdd(n - 1); }
