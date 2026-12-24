import { Money, print, init, str, type Options } from "./words.ts";
import increment, { print as printDepth } from "./other.ts";
import * as other from "./other.ts";
const options: Options = { on: true, use: "yes", init: 5 };
const a = new Money(5), b = new Money(5);
console.log(print(options.use), init(options.init, 1), str(4), options.on);
console.log(a === b, a.equals(b), a !== b, [a].includes(b));
console.log(printDepth({ depth: 3 }), increment(1), other.print({ depth: 4 }));
