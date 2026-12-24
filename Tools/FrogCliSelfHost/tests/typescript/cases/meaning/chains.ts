class City { name: string; zip?: number; constructor(name: string, zip?: number) { this.name = name; this.zip = zip; }
  shout(mark: string = "!"): string { return this.name.toUpperCase() + mark; }
  get size(): number { return this.name.length; }
}
class Person { city?: City; tags?: string[]; say?: (s: string) => string; name: string; constructor(name: string) { this.name = name; } }
const ann = new Person("ann"), bob = new Person("bob");
bob.city = new City("Lyon", 69000); bob.tags = ["x", "y"]; bob.say = (s) => s + " says bob";
const people: (Person | undefined)[] = [ann, bob, undefined];
for (const p of people) {
  console.log(p?.name, p?.city?.name, p?.city?.zip, p?.city?.name.length, p?.city?.shout(), p?.city?.shout("?").length, p?.city?.size);
  console.log(p?.name.toUpperCase(), p?.tags?.length, p?.tags?.[0], p?.tags?.[5], p?.tags?.join("+"), p?.tags?.includes("x"));
  console.log(p?.tags?.map((t) => t + t).join(), p?.tags?.filter((t) => t === "y").length, p?.say?.("hey"), p?.name.indexOf("b"));
  p?.tags?.push("z"); p?.tags?.forEach((t) => console.log(" ", t));
  p?.say?.("unused");
}
function first(p?: Person): string { if (p?.city) { return p.city.name; } return "no city"; }
console.log(first(ann), first(bob), first());
let calls = 0;
const arg = (): string => { calls++; return "a"; };
ann.say?.(arg()); console.log(calls); bob.say?.(arg()); console.log(calls);
const run = (f?: (n: number) => number): number | undefined => f?.(2);
console.log(run(), run((n) => n * 2));
let quiet: (() => void) | undefined;
quiet?.();
quiet = () => { calls = 50; };
quiet?.();
console.log(calls);
const text: string | undefined = calls > 1 ? "Some" : undefined;
console.log(text?.toLowerCase(), text?.length, text?.trim().padStart(6, "."), text?.startsWith("S"));
if (bob.tags?.length) console.log("tags", bob.tags.length);
if (ann.tags?.length === 0) console.log("never"); else console.log("no tags");
console.log(people[1]!.name, bob.city!.zip!);
