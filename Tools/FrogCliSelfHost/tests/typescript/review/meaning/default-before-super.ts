class Shape {
  side: number;
  constructor(side: number) {
    this.side = side;
  }
}
class Square extends Shape {
  constructor(side = 2) {
    super(side);
  }
}
console.log(new Square().side, new Square(5).side);
