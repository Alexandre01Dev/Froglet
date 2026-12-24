class Shape {
  size: number;
  constructor(size: number) { this.size = size; }
}
class Square extends Shape {
  constructor(side: number) {
    const size = side * side;
    super(size);
  }
}
console.log(new Square(3).size);
