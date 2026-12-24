class Item {
  value: number;
  next: Item | undefined;
  constructor(value: number, next?: Item) { this.value = value; this.next = next; }
}
const list = new Item(1, new Item(2, new Item(3)));
let total = 0;
for (let at: Item | undefined = list; at !== undefined; at = at.next) total += at.value;
console.log(total);
