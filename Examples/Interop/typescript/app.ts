// A program in TypeScript alone: frog run app.ts
import { Cart } from "./cart.ts";

const cart = new Cart("Ada");
cart.add({ name: "tea", price: 4.5, quantity: 2 });
cart.add({ name: "cup", price: 7.25, quantity: 1, gift: true });
console.log(cart.describe());
