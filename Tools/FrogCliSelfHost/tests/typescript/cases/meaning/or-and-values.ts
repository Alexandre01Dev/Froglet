function pick(n: number | undefined, s: string | null, b: boolean | undefined): void {
  console.log(n || 5, s || "none", b || false, n ?? 5, s ?? "none", b ?? true);
  console.log(n && n + 1, s && s.length > 1, b && s);
}
pick(0, "", false);
pick(undefined, null, undefined);
pick(3, "abc", true);
pick(0 / 0, "a", true);
let calls = 0;
const call = (n: number): number => { calls++; return n; };
console.log(call(0) || call(4), call(2) || call(9), call(0) && call(8), call(3) && call(8), calls);
const name = "", other = "x";
const shown = name || other || "none";
console.log(shown, name && other, other && name, (name || other) + "!");
const size = 0;
console.log(`${size || "empty"} ${size && "never"} ${name || 12} ${other && 12}`);
console.log("a: " + (size || "none"), size > 1 || "small");
class User { name: string; best?: User; constructor(name: string) { this.name = name; } }
const ann = new User("ann"), bob = new User("bob");
bob.best = ann;
console.log((ann.best || bob).name, (bob.best || bob).name, (ann.best ?? ann).name);
console.log(bob.best && bob.best.name, ann.best && ann.best.name);
const names: string[] = ["a"];
console.log(names[4] || "past", names[0] || "past", names[4] ?? "past");
const list = bob.best ? [bob] : [];
console.log((list || []).length);
const f = (undefined as (() => number) | undefined) || (() => 3);
console.log(f());
ann.best || console.log("none for ann");
bob.best && console.log("one for bob");
bob.best ?? console.log("never");
size || (calls = 100);
calls && calls++;
console.log(calls);
const yes = calls > 5 && calls < 200;
const no = !(yes || calls === 0);
console.log(yes, no, calls > 5 || calls);
