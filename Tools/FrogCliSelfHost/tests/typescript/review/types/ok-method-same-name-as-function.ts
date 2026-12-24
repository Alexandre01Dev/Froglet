function total(xs: number[]): number { let n = 0; for (const x of xs) n += x; return n; }
class Cart {
  prices: number[] = [];
  add(price: number): Cart { this.prices.push(price); return this; }
  total(): number { return total(this.prices); }
}
const cart = new Cart().add(2).add(3);
console.log(cart.total(), total([1]));
