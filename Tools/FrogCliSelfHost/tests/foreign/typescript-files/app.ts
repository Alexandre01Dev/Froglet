import { left } from "./left.ts";
import { right } from "./right.ts";
import { isEven } from "./even.ts";
import pick, { join, twice as double } from "./all.ts";
import { total as food } from "./food/cart.ts";
import { total as tools } from "./tools/cart.ts";
import type { Line } from "./line.ts";

console.log("app");
console.log(left(), right());
console.log(isEven(10), isEven(7));
console.log(pick("a"), join("a", "b"), double(4));
console.log(food([1, 2]), tools([1, 2]), food([3]));
const line: Line = { name: "tea", price: 4.5 };
console.log(line.name, line.price);
