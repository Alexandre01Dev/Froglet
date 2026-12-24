import type { Point } from "./imports-of-types-point.ts";
import { type Point as P, origin } from "./imports-of-types-point.ts";
import * as points from "./imports-of-types-point.ts";
const p: Point = { x: 1, y: 2 };
const q: P = origin();
console.log(p.x + p.y, q.x, points.origin().y);
