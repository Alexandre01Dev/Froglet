// Each function holds one form that frog does not compile, and the message says what to write.
interface Line { name: string; price: number; next?: Line; children: string[] }
class Timer { ticks = 0; readonly step = 1; tick(): number { this.ticks += this.step; return this.ticks; } }

function undefinedValue(lines: Line[]): number { return lines[0].next.price; }
function fib(n: number) { return n < 2 ? n : fib(n - 1) + fib(n - 2); }
function emptyArray(): number { const all = []; return all.length; }
function anyValue(value: any): void { console.log(value); }
function generic<T>(value: T): T { return value; }
function spread(...values: number[]): number { return values.length; }
function twoTypes(value: string | number): void { console.log(value); }
function pattern({ name }: Line): string { return name; }
function wrongType(line: Line): number { return line.name; }
function missingMember(line: Line): string { return line.title; }
function missingField(): Line { return { name: "tea", price: 4.5 }; }
function classLiteral(): Timer { return { ticks: 1, step: 1, tick: () => 1 }; }
function thrown(): void { throw "a text"; }
function walked(word: string): void { for (const letter of word) console.log(letter); }
function readonlyField(timer: Timer): void { timer.step = 2; }
function constValue(): void { const one = 1; one = 2; }
function neverSame(line: Line): boolean { return line.name === 3; }
function noReturn(n: number): number { if (n > 1) return n; }
function tooMany(timer: Timer): number { return timer.tick(1); }
function noName(): number { return nothingHere; }
function notCalled(line: Line): number { return line.price(); }
function shown(line: Line): string { return `${line}`; }
function untyped(value): void { console.log(value); }
function newOf(): void { new Proxy({}, {}); }
console.log("never run");
