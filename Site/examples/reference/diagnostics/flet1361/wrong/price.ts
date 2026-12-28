import { tax } from "./rates.ts";

export function total(value: number): number {
    return value + tax;
}
