interface A { n: number }
function set(a?: A): void { a?.n = 1; }
set();
console.log(1);