interface User { name: string; email?: string; boss?: User; tags?: string[]; age?: number }
const ann: User = { name: "ann", email: "a@x", tags: ["t"], age: 0 };
const bob: User = { name: "bob", boss: ann };
export function info(user?: User): string {
  if (!user) return "-";
  const length = user.name.length;
  return user.name + length;
}
function line(user: User): string {
  const boss = user.boss, email = user.email;
  let text = user.name;
  if (email) text += "<" + email + ">";
  if (boss && boss.email) text += " under " + boss.email.length;
  if (user.boss?.tags !== undefined && user.boss.tags.length > 0) text += " " + user.boss.tags[0];
  if (user.age === undefined || user.age > 0) text += " aged"; else text += " new " + user.age;
  const age = user.age ?? user.boss?.age ?? 99;
  return text + " " + age;
}
console.log(line(ann)); console.log(line(bob));
function top(user: User): User { while (user.boss !== undefined) { user = user.boss; } return user; }
console.log(top(bob).name, top(ann) === ann);
function deep(user: User | undefined): string {
  if (user !== undefined && user.boss !== undefined && user.boss.email !== undefined) { return user.boss.email.toUpperCase(); }
  if (user === undefined) { return "nobody"; }
  return user.email === undefined ? "no mail" : user.email;
}
console.log(deep(bob), deep(ann), deep(undefined), deep({ name: "z" }));
class Cache {
  private last?: string;
  private hits = 0;
  get(key: string): string {
    if (this.last !== undefined && this.last === key) { this.hits++; return this.last + this.hits; }
    this.last = key;
    return this.last.toUpperCase();
  }
  clear() { this.last = undefined; return this.last === undefined; }
}
const cache = new Cache();
console.log(cache.get("k"), cache.get("k"), cache.get("j"), cache.clear(), cache.get("j"));
let found: User | undefined;
for (const user of [ann, bob]) { if (user.boss) { found = user; break; } }
if (found) console.log(found.name, found.boss?.name);
let n: number | undefined;
const set = (to: number | undefined) => { n = to; };
set(4);
if (n !== undefined) { n += 1; n++; console.log(n); }
const text = n === undefined ? "none" : "n" + n;
console.log(text);
function either(a?: number, b?: number) { if (a === undefined && b === undefined) return 0; if (a === undefined) return b ?? 0; return a + (b === undefined ? 0 : b); }
console.log(either(), either(1), either(undefined, 2), either(3, 4));
