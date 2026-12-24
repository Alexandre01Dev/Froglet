class Item {
  value: number;
  next: Item | undefined = undefined;
  constructor(value: number) { this.value = value; }
}
const first = new Item(1);
first.next = new Item(2);
first.next.next = new Item(3);
let at: Item | undefined = first;
let sum = 0;
while (at !== undefined) { sum += at.value; at = at.next; }
console.log(sum, at === undefined);
