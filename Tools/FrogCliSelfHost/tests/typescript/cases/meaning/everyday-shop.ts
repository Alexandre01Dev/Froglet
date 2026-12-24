// A shop: optional fields, defaults, callbacks, chains.
interface Address { street: string; city?: string }
interface Customer { name: string; email?: string; address?: Address; level: "gold" | "silver" | "none" }
interface Line { name: string; price: number; quantity: number; gift?: boolean; note?: string }
interface Order { id: number; customer: Customer; lines: Line[]; coupon?: string }
type Rule = (order: Order, total: number) => number;

const rules: Rule[] = [
  (order, total) => (order.customer.level === "gold" ? total * 0.9 : total),
  (order, total) => { if (order.coupon === "TEN" && total > 20) return total - 10; return total; },
  (_, total) => Math.round(total * 100) / 100,
];
function lineTotal(line: Line, tax = 0.2): number { return line.gift ? 0 : line.price * line.quantity * (1 + tax); }
function total(order: Order): number {
  let sum = order.lines.reduce((all, line) => all + lineTotal(line), 0);
  for (const rule of rules) sum = rule(order, sum);
  return sum;
}
function label(customer: Customer): string {
  const where = customer.address?.city ?? customer.address?.street ?? "nowhere";
  return `${customer.name || "anonymous"} <${customer.email ?? "no email"}> (${where})`;
}
const orders: Order[] = [
  { id: 1, customer: { name: "Ada", level: "gold", email: "ada@example.org", address: { street: "1 Main St", city: "Lyon" } },
    lines: [{ name: "tea", price: 4.5, quantity: 2 }, { name: "cup", price: 7.25, quantity: 1, gift: true }] },
  { id: 2, customer: { name: "", level: "none", address: { street: "Hill Rd" } }, lines: [{ name: "pot", price: 30, quantity: 1, note: "blue" }], coupon: "TEN" },
  { id: 3, customer: { name: "Bob", level: "silver" }, lines: [] },
];
orders.forEach((order, i) => {
  console.log(`#${i + 1}`, label(order.customer), total(order), order.lines.length ? "" : "(empty)");
  for (const line of order.lines) console.log("  -", line.name.padEnd(5, "."), line.quantity, line.gift, line.note === undefined ? "no note" : line.note || "empty note");
});
const names = orders.map((o) => o.customer.name).filter((n) => n);
console.log(names.join(" & "), names.length, orders.filter((o) => o.lines.length > 0 && !o.coupon).length);
const best = orders.reduce((a, b) => (total(a) >= total(b) ? a : b));
console.log("best:", best.id, best.customer.address?.city);
let count = 0;
const visit = (order?: Order): number => { if (!order) return count; count += order.lines.length; return visit(orders[order.id]); };
console.log(visit(orders[0]));
