interface Named {
  name: string;
}
interface Item extends Named {
  price: number;
}
function label(it: Named): string {
  return "<" + it.name + ">";
}
const tea: Item = { name: "tea", price: 3 };
console.log(label(tea));
