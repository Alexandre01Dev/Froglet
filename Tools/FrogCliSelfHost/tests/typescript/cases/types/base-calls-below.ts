class Base {
  parts: string[] = [];
  constructor(readonly id: number) { this.setup(); this.parts.push("base " + this.size()); }
  setup(): void { this.parts.push("setup"); }
  size(): number { return this.id; }
}
class Wide extends Base {
  width: number;
  extra?: string;
  constructor(id: number) { super(id); this.width = id * 2; this.reset(); }
  setup() { super.setup(); this.parts.push("wide"); this.parts.push(this.extra ?? "no extra"); }
  reset() { this.extra = "x" + this.width; }
}
class Late {
  title!: string;
  count: number;
  constructor(ready: boolean) {
    this.count = 0;
    if (ready) this.open();
  }
  open() { this.title = "open"; this.count += 1; }
}
console.log(new Wide(3).parts.join("|"), new Wide(4).extra ?? "none");
const late = new Late(false);
late.open();
console.log(late.title, late.count, new Late(true).title.length);
