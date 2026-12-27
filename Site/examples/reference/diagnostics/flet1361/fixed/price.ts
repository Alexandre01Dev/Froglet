import { vat } from "./rates.ts";

export function total(value: number): number {
    return value + vat;
}
