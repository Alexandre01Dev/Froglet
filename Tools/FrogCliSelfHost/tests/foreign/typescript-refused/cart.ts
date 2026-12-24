export type Prices = number[];
export function total(prices: Prices): number { return prices.reduce((sum, price) => sum + price, 0); }
export const none: Prices = [];
