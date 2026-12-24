export class Square {
  side: number;
  constructor(side: number) { this.side = side; }
}

export function unit(): Square { return new Square(1); }
