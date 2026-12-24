interface Options { size?: number; name?: string; tags?: string[]; run?: () => number }
class Store { options: Options = {}; reads = 0; get now(): Options { this.reads++; return this.options; } }
const store = new Store();
store.now.size ??= 3; store.now.size ??= 4;
store.options.name ||= "none"; store.options.name ||= "never";
store.options.name &&= store.options.name + "!";
store.options.tags ??= []; store.options.tags.push("a");
(store.options.tags ??= ["no"]);
store.options.run ??= () => 7;
console.log(store.reads, store.options.size, store.options.name, store.options.tags?.join(), store.options.run?.());
let n = 0, calls = 0;
const five = (): number => { calls++; return 5; };
n ||= five(); n ||= five(); n &&= five() + 1; n ??= 9;
console.log(n, calls);
const xs = [0, 1];
let i = 0;
xs[i++] ||= 8; xs[i++] ||= 9; xs[i++] ??= 10;
console.log(xs.join(), i);
function first(x?: string): string { x ??= "given"; return x.toUpperCase(); }
console.log(first(), first("a"), first(""));
const cached: (number | undefined)[] = [undefined, undefined];
function cost(at: number): number { cached[at] ??= at * 10; return cached[at] ?? -1; }
console.log(cost(1), cost(1), cached[0], cached[1]);
for (let k = 0; k < 2; k++) { let label: string | null = null; if (k) label ??= "one"; console.log(label); }
