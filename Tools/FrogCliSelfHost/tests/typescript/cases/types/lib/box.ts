import { type Sized } from "./shapes.ts";
export default class { w: number; constructor(w: number) { this.w = w; } size() { return this.w * 100; } }
export function label(it: Sized): string { return "box of " + it.size(); }
