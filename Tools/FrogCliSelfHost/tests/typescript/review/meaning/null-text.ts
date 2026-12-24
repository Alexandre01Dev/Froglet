function find(id: number): string | null {
  return id === 1 ? "one" : null;
}
console.log(find(1), find(2));
