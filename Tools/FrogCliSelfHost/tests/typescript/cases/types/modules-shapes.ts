import { Circle, total, type Sized, make, Registry } from "./lib/shapes.ts";
import * as shapes from "./lib/shapes.ts";
import Box, { label as named } from "./lib/box.ts";
class Own implements Sized { side: number; constructor(side: number) { this.side = side; } size() { return this.side; } }
const label = "local";
const all: shapes.Sized[] = [new Circle(1), new shapes.Circle(2), new Own(3), new Box(4), { size: () => 5 }];
console.log(total(all), make(6).size(), named(new Box(1)), label);
Registry.add("a"); shapes.Registry.add("b");
console.log(Registry.names.join(), shapes.Registry.count);
