function size(n: number): string {
  switch (n) {
    case 1: return "one";
    default: return "many";
  }
}
try { throw new Error("no"); } catch { console.log(size(1), size(2)); }
