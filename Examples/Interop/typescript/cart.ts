/** A line of a cart. */
export interface Line {
  name: string;
  price: number;
  quantity: number;
  gift?: boolean;
}

/** What a cart costs: a gift costs nothing. */
export function total(lines: Line[]): number {
  return lines.filter((line) => !line.gift).reduce((sum, line) => sum + line.price * line.quantity, 0);
}

/** A cart that knows how it is paid. */
export class Cart {
  private lines: Line[] = [];

  constructor(readonly owner: string) {}

  add(line: Line): number {
    this.lines.push(line);
    return this.lines.length;
  }

  describe(): string {
    const parts = this.lines.map((line) => `${line.quantity} x ${line.name}`);
    return `${this.owner}: ${parts.join(", ")}, ${total(this.lines)}`;
  }
}
