class Box {
  size_ = 1;
  set size(n: number) { this.size_ = n * 2; }
  get size(): number { return this.size_; }
}
const box = new Box();
box.size = 5;
console.log(box.size);
