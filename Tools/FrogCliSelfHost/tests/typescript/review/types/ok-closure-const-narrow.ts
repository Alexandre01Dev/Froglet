function add(xs: number[], given?: number): string {
  const by = given;
  if (by === undefined) return "none";
  return xs.map((x) => x + by).join(" ");
}
console.log(add([1, 2], 10), add([1]));
