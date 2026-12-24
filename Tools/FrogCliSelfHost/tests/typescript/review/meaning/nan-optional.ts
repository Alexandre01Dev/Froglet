function show(n?: number): string {
  return n ? "yes" : "no";
}
console.log(show(0 / 0), show(1), show());
