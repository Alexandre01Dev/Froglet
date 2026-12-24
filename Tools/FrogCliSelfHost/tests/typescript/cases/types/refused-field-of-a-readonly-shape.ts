interface P { x: number }
class Q { get x() { return 1; } }
function set(p: P) { p.x = 2; }
const p: P = { x: 0 };
set(p);
const q: P = new Q();
console.log(p.x, q.x);
