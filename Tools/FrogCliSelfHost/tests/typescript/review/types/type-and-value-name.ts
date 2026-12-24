interface Point { x: number; y: number }
function Point(x: number, y: number): Point { return { x: x, y: y }; }
const p = Point(1, 2);
console.log(p.x, p.y);
