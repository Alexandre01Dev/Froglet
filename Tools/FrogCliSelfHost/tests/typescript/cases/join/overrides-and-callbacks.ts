class Account { private balance = 0; readonly log: string[] = []; limit?: number; onChange?: (n: number) => void;
  deposit(n: number): boolean { if (n <= 0) { return false; } this.balance += n; this.log.push(`+${n}`); this.onChange?.(this.balance); return true; }
  take(n: number): number | undefined { const max = this.limit ?? this.balance; if (n > max || n > this.balance) return; this.balance -= n; this.log.push("-" + n); this.onChange?.(this.balance); return this.balance; }
  get total(): number { return this.balance; } }
class Savings extends Account { rate: number; constructor(rate: number) { super(); this.rate = rate; } deposit(n: number): boolean { const ok = super.deposit(n); if (ok) super.deposit(n * this.rate); return ok; } take(n: number): number | undefined { return super.take(n); } }
const seen: number[] = []; const a: Account = new Savings(0.5); a.onChange = (n) => { seen.push(n); };
console.log(a.deposit(10), a.deposit(-1), a.total, a.take(100), a.take(5), a.log.join(" "), seen.join());
a.limit = 1; console.log(a.take(2), a.take(1)); a.limit = undefined; console.log(a.take(2));
type Op = "add" | "sub" | "mul"; interface Step { op: Op; by: number }
function run(steps: Step[], start = 0): number { let v = start; for (const s of steps) { switch (s.op) { case "add": v += s.by; break; case "sub": v -= s.by; break; case "mul": v *= s.by; } } return v; }
const ops: Op[] = ["add", "mul", "sub"]; console.log(run(ops.map((op, i) => ({ op, by: i + 2 }))), run([], 7), run([{ op: "sub", by: 1 }]));
function parse(parts: string[]): { ok: boolean; value?: number; error?: string } { if (parts.length === 0) { return { ok: false, error: "empty" }; } let n = 0; for (const p of parts) { const d = "0123456789".indexOf(p); if (d < 0) return { ok: false, error: "bad " + p }; n = n * 10 + d; } return { ok: true, value: n }; }
for (const t of [["1", "2"], [], ["x"]]) { const r = parse(t); if (r.ok) { console.log("value", r.value); } else { console.log("error", r.error); } }
class Tree { left?: Tree; right?: Tree; constructor(public v: number) {} insert(v: number): Tree { if (v < this.v) { if (this.left) { this.left.insert(v); } else { this.left = new Tree(v); } } else if (this.right === undefined) { this.right = new Tree(v); } else { this.right.insert(v); } return this; } walk(f: (v: number, d: number) => void, d: number = 0): void { this.left?.walk(f, d + 1); f(this.v, d); this.right?.walk(f, d + 1); } }
const tree = new Tree(5).insert(2).insert(8).insert(1).insert(9); let out = ""; tree.walk((v, d) => { out += `${v}@${d} `; }); console.log(out.trim()); let count = 0; tree.walk(() => count++); console.log(count, tree.left?.left?.v, tree.right?.left?.v);
function memo(f: (n: number) => number): (n: number) => number { const keys: number[] = []; const vals: number[] = []; return (n) => { for (let i = 0; i < keys.length; i++) { if (keys[i] === n) return vals[i]; } const v = f(n); keys.push(n); vals.push(v); return v; }; }
let calls = 0; const sq = memo((n) => { calls++; return n * n; }); console.log(sq(4), sq(4), sq(5), calls);
let i = 5; while (true) { i--; if (i === 3) continue; if (i < 1) break; } console.log(i); do { i++; if (i === 2) continue; } while (i < 4); console.log(i);
