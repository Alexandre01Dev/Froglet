import { nameOf, Box, sum } from "./in-another-file-part.ts";
const box = new Box("tea");
console.log(nameOf(box), nameOf(), sum([1, 2]));
box.next = new Box("cup");
if (box.next) { box.grow(); console.log(box.next.name.length, `${box.next!.name}`); }
