import { left } from "./left.js";
import { right } from "./right";
import { shared, tick } from "./deep";
console.log("app", left(), right(), shared, tick());
