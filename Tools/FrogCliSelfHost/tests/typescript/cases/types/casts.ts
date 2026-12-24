class Shape { kind = "shape"; }
class Circle extends Shape { r = 2; }
const shape: Shape = new Circle();
console.log((shape as Circle).r);
