import { Cart, cheapest, type Line } from "./cart.ts";
import * as money from "./money.ts";

const lines: Line[] = [
  { name: "lamp", price: 2495, quantity: 1 },
  { name: "bulb", price: 399, quantity: 4, note: "warm" },
  { quantity: 2, name: "cable", price: 1250 },
];

const cart = new Cart("Ada");
for (const line of lines) cart.add(line);
console.log(cart.describe());

const best = cheapest(lines);
if (best !== undefined) {
  console.log("cheapest:", best.name, money.format(best.price));
}
console.log("nothing:", cheapest([])?.name);

let steps = 0;
for (let n = 27; n !== 1; steps++) {
  if (n % 2 === 0) {
    n = n / 2;
    continue;
  }
  n = 3 * n + 1;
}
console.log(`27 takes ${steps} steps, 1/3 is ${1 / 3}, 1/0 is ${1 / 0}`);

const compose = (f: (x: number) => number, g: (x: number) => number) => (x: number) => g(f(x));
const half = (x: number) => x / 2;
console.log(compose(half, (x) => x - 0.5)(9), [3, 1, 2].filter((x) => x > 1).join("+"));

cart.status = "paid";
console.log(cart.status, cart.id, cart.total > 5000 && cart.owner.length === 3);
