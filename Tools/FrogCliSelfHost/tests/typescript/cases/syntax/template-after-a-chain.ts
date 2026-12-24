interface A { tag: (s: TemplateStringsArray) => string }
function f(a?: A): void { a?.tag`x`; }
f();
console.log(1);