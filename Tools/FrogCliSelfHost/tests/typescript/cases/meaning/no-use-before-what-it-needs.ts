function f(): number {
  const n = g();
  const base = 1;
  function g(): number { return base; }
  return n;
}
try { console.log(f()); } catch { console.log("too early"); }
