export interface Sized { size(): number; }
export class Circle { r: number; constructor(r: number) { this.r = r; } size(): number { return this.r * 2; } }
export function total(all: Sized[]): number { let sum = 0; for (const one of all) sum += one.size(); return sum; }
export const make = (r: number): Sized => new Circle(r);
export class Registry {
  static names: string[] = [];
  static get count() { return Registry.names.length; }
  static add(name: string) { this.names.push(name); }
}
