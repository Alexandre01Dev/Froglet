class A { static n = 1; static { A.n = 2; } }
console.log(A.n);
