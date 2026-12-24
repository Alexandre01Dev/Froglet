import { total as food } from "./food/cart.ts";
import { total as tools } from "./tools/cart.ts";

console.log(food([1, 2]), tools([1, 2]), food([3]));
