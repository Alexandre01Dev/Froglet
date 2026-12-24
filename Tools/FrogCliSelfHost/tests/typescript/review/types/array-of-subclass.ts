class Shape { area(): number { return 0; } }
class Square extends Shape { area(): number { return 4; } }
function sum(shapes: Shape[]): number {
  let total = 0;
  for (const one of shapes) total += one.area();
  return total;
}
const squares = [new Square(), new Square()];
console.log(sum(squares));
