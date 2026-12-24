interface Item {
  name: string;
  next?: Item;
}
const last: Item = { name: "b" };
let at: Item = { name: "a", next: last };
if (at.next !== undefined) {
  at = at.next;
  console.log(at.name, at.next === undefined);
}
