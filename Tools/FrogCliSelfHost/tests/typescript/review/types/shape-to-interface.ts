interface Point { x: number; y: number }
function sum(p: Point): number { return p.x + p.y; }
const p = { x: 1, y: 2 };
console.log(sum(p));
