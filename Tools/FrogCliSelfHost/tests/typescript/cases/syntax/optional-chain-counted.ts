interface A { n: number }
function set(a?: A): void { a?.n++; }
set();
console.log(1);