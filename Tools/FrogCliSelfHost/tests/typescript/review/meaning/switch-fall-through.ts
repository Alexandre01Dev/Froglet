function name(n: number): string {
  switch (n) {
    case 1:
    case 2:
      return "few";
    default:
      return "many";
  }
}
console.log(name(1), name(2), name(3));
