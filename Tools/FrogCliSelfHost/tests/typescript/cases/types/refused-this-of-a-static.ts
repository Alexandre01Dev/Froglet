class A { static n = 1; static it() { const me = this; return me.n; } }
console.log(A.it());
