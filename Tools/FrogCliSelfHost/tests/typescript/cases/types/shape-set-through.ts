// A field given another value through the interface is the field of the object.
interface Counter { count: number; note?: string; }
class Clicks {
  count = 0;
  note?: string;
  click() { this.count++; }
}
class Steps {
  private all = 0;
  note?: string;
  get count(): number { return this.all; }
  set count(value: number) { this.all = value * 10; }
}
function add(to: Counter, by: number): void {
  to.count += by;
  to.count++;
  to.note = "added " + by;
}
const clicks = new Clicks();
clicks.click();
add(clicks, 2);
const steps = new Steps();
add(steps, 1);
const own: Counter = { count: 5 };
add(own, 1);
console.log(clicks.count, clicks.note, steps.count, steps.note, own.count, own.note ?? "none");
