import { here } from "./lib/points.ts";
class Point { y = 2; }
const b = { at: new Point() };
console.log(b.at.y, here());
