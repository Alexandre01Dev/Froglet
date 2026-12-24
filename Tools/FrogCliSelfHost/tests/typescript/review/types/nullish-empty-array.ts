function count(names?: string[]): number {
  const all = names ?? [];
  return all.length;
}
console.log(count(), count(["a"]));
