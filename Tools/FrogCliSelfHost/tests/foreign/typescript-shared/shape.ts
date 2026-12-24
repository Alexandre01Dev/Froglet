import type { Square } from "./square.ts";

export function name(square: Square | undefined): string {
  return square === undefined ? "none" : "a square of " + square.side;
}
