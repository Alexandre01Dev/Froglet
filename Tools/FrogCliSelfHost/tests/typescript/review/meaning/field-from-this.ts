class A {
  n = 1;
  m = this.n + 1;
  twice = (): number => this.n * 2;
}
const a = new A();
console.log(a.m, a.twice());
