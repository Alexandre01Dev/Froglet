class Shape { area(): number { return 1; } }
class Square extends Shape { area(): number { return 4; } }
const all = [new Square(), new Shape()];
let sum = 0;
for (const one of all) sum += one.area();
console.log(sum);
