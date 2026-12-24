function sign(n: number) {
  if (n < 0) return "neg";
  return "pos";
}
console.log(sign(-1), sign(1));
