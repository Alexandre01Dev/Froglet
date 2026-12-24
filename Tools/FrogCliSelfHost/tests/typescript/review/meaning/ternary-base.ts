class Shape {
  size = 1;
}
class Circle extends Shape {
  r = 9;
}
function pick(round: boolean): Shape {
  const a = new Circle();
  const b = new Shape();
  return round ? a : b;
}
console.log(pick(true).size, pick(false).size);
