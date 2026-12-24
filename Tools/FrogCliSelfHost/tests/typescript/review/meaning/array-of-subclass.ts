class Shape {
  name = "shape";
}
class Circle extends Shape {
  r = 1;
}
function count(all: Shape[]): number {
  return all.length;
}
const circles = [new Circle(), new Circle()];
console.log(count(circles));
