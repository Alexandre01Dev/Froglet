interface Item {
  name: string;
}
const item: Item = { name: "tea" };
let calls = 0;
function pick(): Item {
  calls += 1;
  return item;
}
pick().name += "!";
console.log(calls, item.name);
