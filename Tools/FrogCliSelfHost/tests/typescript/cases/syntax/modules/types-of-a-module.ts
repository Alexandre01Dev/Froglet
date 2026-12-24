import * as shapes from "./parts/shapes.ts";
import type * as types from "./parts/shapes.ts";
const square: types.Square = { side: 3 };
function twice(one: shapes.Square): shapes.Square { return { side: one.side * 2 }; }
console.log(shapes.area(twice(square)));
