import type { Loud } from "./parts/says-one.ts";
import { type Loud as Louder, two } from "./parts/says-two.ts";
export { three } from "./parts/says-three.ts";
export type { Loud } from "./parts/says-one.ts";
const one: Loud = { level: 1 };
const other: Louder = { level: two };
console.log("app", one.level + other.level);
