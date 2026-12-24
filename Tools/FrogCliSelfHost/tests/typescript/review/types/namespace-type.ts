import * as shapes from "./lib/shapes.ts";
function width(size: shapes.Size): number { return size.w; }
console.log(width({ w: 3 }));
