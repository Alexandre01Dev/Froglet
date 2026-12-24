import { format, withVat } from "./money.ts";

export interface Line {
  readonly name: string;
  price: number;
  quantity: number;
  note?: string;
}

export type Status = "open" | "paid" | "cancelled";

let made = 0;

export class Cart {
  private lines: Line[] = [];
  status: Status = "open";
  readonly id: number;

  constructor(readonly owner: string, private limit: number = 10) {
    made += 1;
    this.id = made;
  }

  add(line: Line): this_is_fine {
    if (this.status !== "open") {
      throw new Error(`cart ${this.id} is ${this.status}`);
    }
    this.lines.push(line);
    return this.lines.length <= this.limit;
  }

  get total(): number {
    return this.lines.reduce((sum, line) => sum + line.price * line.quantity, 0);
  }

  describe(): string {
    const parts = this.lines.map((line) => {
      const note = line.note ? ` (${line.note})` : "";
      return `${line.quantity} x ${line.name}${note}: ${format(line.price * line.quantity)}`;
    });
    return `${this.owner}'s cart\n  ${parts.join("\n  ")}\n  total ${format(withVat(this.total))}`;
  }
}

type this_is_fine = boolean;

export function cheapest(lines: Line[]): Line | undefined {
  let found: Line | undefined;
  for (const line of lines) {
    if (found === undefined || line.price < found.price) found = line;
  }
  return found;
}

console.log("cart.ts is ready");
