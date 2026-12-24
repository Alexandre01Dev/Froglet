// What a function reads may not have its value yet: most programs never meet it, and Node stops there with a ReferenceError.
import { register, total } from "./registry.ts";
const names: string[] = [];
register((name) => { names.push(name + suffix()); });
let count = 0;
const suffix = (): string => { count += 1; return "#" + count + mark; };
const mark = "!";
total("first");
total("second");
console.log(names.join(" "), count);
show();
function show(): void { console.log("late is", late); }
const late = Math.floor(7.9);
console.log("never here");
