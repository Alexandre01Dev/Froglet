import { isEven } from "./even.ts";
console.log("odd");
export function isOdd(n: number): boolean { return n === 0 ? false : isEven(n - 1); }
