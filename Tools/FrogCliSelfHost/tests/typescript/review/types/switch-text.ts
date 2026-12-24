function price(size: string): number {
  switch (size) {
    case "small": return 1;
    case "big": return 3;
    default: return 2;
  }
}
console.log(price("small"), price("big"), price("other"));
