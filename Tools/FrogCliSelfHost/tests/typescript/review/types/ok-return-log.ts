function log(n: number): void {
  if (n > 1) return console.log("big", n);
  console.log("small", n);
}
log(1);
log(2);
