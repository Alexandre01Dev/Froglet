function size(n?: number): number {
  return n || 5;
}
console.log(size(0), size(2), size());
