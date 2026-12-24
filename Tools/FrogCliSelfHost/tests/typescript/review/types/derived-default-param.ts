class Shape {
  name: string;
  constructor(name: string) { this.name = name; }
}
class Square extends Shape {
  side: number;
  constructor(name: string, side: number = 5) {
    super(name);
    this.side = side;
  }
}
const one = new Square("small");
console.log(one.name, one.side, new Square("big", 9).side);
