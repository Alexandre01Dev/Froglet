function add(xs: number[], by: number | undefined): string {
  if (by === undefined) return "none";
  return xs.map((x) => x + by).join(" ");
}
console.log(add([1, 2], 10), add([1], undefined));
