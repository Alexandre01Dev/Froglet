console.log("cart");
export interface Line { price: number }
export default class Cart {
  private lines: Line[] = [];
  add(line: Line): void { this.lines.push(line); }
  total(): number { return this.lines.reduce((sum, line) => sum + line.price, 0); }
}
export const empty = (): Cart => new Cart();
