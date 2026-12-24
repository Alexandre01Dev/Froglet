class Item {
  value: number;
  next: Item | undefined = undefined;
  constructor(value: number) { this.value = value; }
}
const first = new Item(1);
first.next = new Item(2);
let at = first;
while (at.next !== undefined) {
  at = at.next;
  if (at.next === undefined) console.log("last");
  console.log(at.next === undefined ? "end" : "more");
}
console.log(at.value);
