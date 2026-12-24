type Kind = "deposit" | "withdraw" | "fee";
interface Entry { kind: Kind; amount: number; note?: string }
interface Report { title: string; lines(): string[] }
abstract class Account implements Report {
  static #next = 100;
  static readonly bank = "Froglet";
  readonly id: number;
  protected entries: Entry[] = [];
  private closed = false;
  constructor(readonly_owner: string, start = 0) {
    this.owner = readonly_owner;
    Account.#next += 1;
    this.id = Account.#next;
    if (start > 0) this.note({ kind: "deposit", amount: start, note: "start" });
  }
  readonly owner: string;
  get title() { return Account.bank + " " + this.id + " of " + this.owner; }
  get balance(): number { return this.entries.reduce((sum, one) => sum + (one.kind === "deposit" ? one.amount : -one.amount), 0); }
  protected note(entry: Entry): void { if (!this.closed) this.entries.push(entry); }
  deposit(amount: number) { this.note({ kind: "deposit", amount }); return this; }
  abstract withdraw(amount: number): boolean;
  close() { this.closed = true; }
  lines(): string[] { return this.entries.map((one) => one.kind + " " + one.amount + (one.note !== undefined ? " (" + one.note + ")" : "")); }
}
class Current extends Account {
  limit?: number;
  withdraw(amount: number): boolean {
    if (this.balance + (this.limit ?? 0) < amount) return false;
    this.note({ kind: "withdraw", amount });
    if (this.balance < 0) this.note({ kind: "fee", amount: 1, note: "below zero" });
    return true;
  }
}
class Savings extends Account {
  rate: number;
  constructor(owner: string, rate: number) { super(owner, 50); this.rate = rate; }
  withdraw(amount: number) { return amount <= 10 && this.take(amount); }
  private take(amount: number) { this.note({ amount, kind: "withdraw" }); return true; }
  year() { const gain = this.balance * this.rate; this.deposit(gain); return gain; }
  get title() { return super.title + " at " + this.rate; }
}
function print(report: Report): void { console.log(report.title); for (const line of report.lines()) console.log("  " + line); }
const ann = new Current("Ann", 20), bob = new Savings("Bob", 0.5);
ann.limit = 30;
console.log(ann.withdraw(45), ann.withdraw(10), ann.withdraw(5), bob.withdraw(11), bob.withdraw(10), bob.year());
const accounts: Account[] = [ann, bob];
accounts.forEach((one) => one.deposit(1));
ann.close(); ann.deposit(1000);
for (const one of accounts) print(one);
print({ title: "total", lines: () => accounts.map((one) => one.owner + "=" + one.balance) });
let best: Account | undefined;
for (const one of accounts) if (best === undefined || one.balance > best.balance) best = one;
console.log(best?.owner, accounts.filter((one) => one.balance < 0).length, ann.balance < bob.balance);
