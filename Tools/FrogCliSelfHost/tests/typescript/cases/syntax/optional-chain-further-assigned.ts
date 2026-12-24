interface A { n: number }
interface B { a: A }
function set(b?: B): void { b?.a.n = 1; }
set();
console.log(1);