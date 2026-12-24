const type = "t", get = 3, set = 4, from = 5, as = 6, is = 7, any = 8, string = "s", namespace = 9;
const async = (n: number): number => n + 1;
let number: number = 10;
number += of(1);
function of(declare: number, out = 2): number { return declare + out; }
for (const type of [7, 8]) console.log(type);
console.log(type, get, set, from, as, is, any, string, namespace, async(4), number);
const o = { type: "x", get: 1, set: 2, static: 3, of: 4, as: 5, in: 6, new: 7, default: 8, async, from };
console.log(o.type, o.get + o.set + o.static, o.of, o.as, o.in, o.new, o.default, o.async(1), o.from);
type Of = { readonly: boolean; get(): number };
