class T {
  raw = 0;
  set x(v: number) {
    this.raw = v * 2;
  }
}
const t = new T();
t.x = 5;
console.log(t.raw);
