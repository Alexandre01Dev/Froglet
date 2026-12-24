class A { n = 1; }
function f(a: A) { return a.n; }
console.log(f({ n: 2 }));
