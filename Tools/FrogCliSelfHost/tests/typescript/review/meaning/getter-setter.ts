class T {
  raw = 1;
  get x(): number {
    return this.raw;
  }
  set x(v: number) {
    this.raw = v * 2;
  }
}
const t = new T();
t.x = 5;
console.log(t.x);
