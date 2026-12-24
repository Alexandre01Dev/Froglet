class Box {
  size_ = 1;
  get size(): number { return this.size_; }
  set size(n: number) { this.size_ = n * 2; }
}
const box = new Box();
console.log(box.size + 1);
box.size = 5;
console.log(box.size);
