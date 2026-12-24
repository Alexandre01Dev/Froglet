// Accounts: errors, finally, counters kept by closures, methods that change fields.
type Kind = "deposit" | "withdraw" | "fee";
interface Entry { kind: Kind; amount: number; balance: number; memo?: string }
class Account {
  readonly id: number;
  owner: string;
  private entries: Entry[] = [];
  private balance = 0;
  private locked = false;
  constructor(owner: string, first = 0) { this.id = nextId(); this.owner = owner; if (first) this.deposit(first, "first"); }
  deposit(amount: number, memo?: string): number { return this.move("deposit", amount, memo); }
  withdraw(amount: number, memo?: string): number {
    if (amount > this.balance) throw new Error(`${this.owner} has only ${this.balance}, not ${amount}`);
    return this.move("withdraw", amount, memo);
  }
  private move(kind: Kind, amount: number, memo?: string): number {
    if (this.locked) throw new Error("locked");
    this.locked = true;
    try {
      if (!(amount > 0)) throw new Error("bad amount: " + amount);
      let sign = 1;
      switch (kind) {
        case "withdraw":
        case "fee":
          sign = -1;
          break;
        case "deposit":
          sign = 1;
      }
      this.entries.push({ kind, amount, balance: (this.balance += sign * amount), memo });
      return this.balance;
    } finally {
      this.locked = false;
    }
  }
  get size(): number { return this.entries.length; }
  last(): Entry | undefined { return this.entries[this.entries.length - 1]; }
  each(f: (entry: Entry, i: number) => void): void { this.entries.forEach(f); }
  sum(kind: Kind): number { let all = 0; for (let i = 0; i < this.entries.length; i++) { if (this.entries[i].kind !== kind) continue; all += this.entries[i].amount; } return all; }
}
const nextId = (() => { let id = 100; return () => id++; })();
function attempt(name: string, work: () => number): number | null {
  let done = false;
  try { const got = work(); done = true; return got; }
  catch (e: any) { console.log(`${name}: ${e.message}`); return null; }
  finally { console.log(name, done ? "done" : "failed"); }
}
const ann = new Account("Ann", 50), bob = new Account("Bob");
const results = [
  attempt("pay", () => ann.withdraw(20, "tea")),
  attempt("too much", () => ann.withdraw(200)),
  attempt("nothing", () => bob.deposit(0)),
  attempt("nan", () => bob.deposit(0 / 0)),
  attempt("move", () => { const n = ann.withdraw(10); bob.deposit(10, "from Ann"); return n; }),
];
results.forEach((r, i) => console.log(i, r === null ? "none" : r * 2));
ann.each((e, i) => console.log(i, e.kind, e.amount, e.balance, e.memo));
bob.each((e) => console.log(e.kind, e.memo ?? "-"));
console.log(ann.id, bob.id, ann.size, bob.last()?.balance, new Account("Eve").last()?.balance, ann.sum("withdraw"), ann.last()!.memo);
