class Box {
  get = 1
  set = 2
  static_ = 3
  of: number = 4
  async = 5
  readonly type = "box"
  #in = 6
  is(n: number): boolean { return n === this.#in }
  as(): number { return this.get + this.set }
  delete(of: number): number { return of - this.of }
  get size(): number { return this.async }
}
const box = new Box
console.log(box.get, box.set, box.static_, box.of, box.async, box.type)
console.log(box.is(6), box.as(), box.delete(9), box.size)
