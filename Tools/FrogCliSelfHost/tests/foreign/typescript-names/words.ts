// Names that are words of Froglet, or that Froglet gives a meaning to.
export interface Options { on: boolean; use: string; init: number }
export class Money {
  constructor(readonly cents: number) {}
  equals(other: Money): boolean { return this.cents === other.cents; }
  hashCode(): number { return this.cents; }
}
export function print(event: string): string { return `print ${event}`; }
export function init(ref: number, fun: number): number { const $sum = ref + fun; return $sum; }
export const str = (match: number): number => match * 2;
const emit = 3;
let include = emit + 1;
include += 1;
console.log(include, print("x"));
