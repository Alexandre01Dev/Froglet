abstract class Shape {
  abstract area(): number;
  show(): string {
    return "area " + this.area();
  }
}
class Square extends Shape {
  side = 3;
  area(): number {
    return this.side * this.side;
  }
}
console.log(new Square().show());
