interface Node4 { value: number; next?: Node4; }
class List4 {
  head?: Node4;
  size = 0;
  push(value: number) {
    const node: Node4 = { value };
    if (this.head === undefined) { this.head = node; }
    else {
      let last = this.head;
      while (last.next) last = last.next;
      last.next = node;
    }
    this.size += 1;
    return this.head.value;
  }
  second(): number {
    if (!this.head || !this.head.next) return -1;
    const first = this.head;
    this.head = this.head.next;
    const value = this.head.value;
    if (this.head.next !== undefined) { this.head = first; return value + 100; }
    this.head = first;
    return value;
  }
}
const list = new List4();
console.log(list.push(1), list.push(2), list.second(), list.push(3), list.second(), list.size);
let node = list.head;
if (node !== undefined && node.next !== undefined) {
  node = node.next;
  console.log(node.value);
  if (node.next) { const node = "shadow"; console.log(node.length); }
  console.log(node.next === undefined ? -1 : node.next.value);
}
