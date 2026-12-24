interface Line { name: string; price: number; gift?: boolean }
function say(word: string): string { console.log("make " + word); return word; }
function count(n: number): number { console.log("count", n); return n; }
const line: Line = { price: count(2), name: say("tea") };
console.log(line.name, line.price, line.gift);
