import { format } from "./money.ts";

export function total(prices: number[]): string {
  const first: string = prices.length;
  return first + format(1);
}
