class Cart {
  lines: string[] = ["a", "b"];
  count() { return this.lines.slice(1).length; }
  twice() { return this.count() * 2; }
}
console.log(new Cart().twice());
