function find(id: number): string | undefined {
  return id === 1 ? "one" : undefined;
}
console.log(find(2) === null);
