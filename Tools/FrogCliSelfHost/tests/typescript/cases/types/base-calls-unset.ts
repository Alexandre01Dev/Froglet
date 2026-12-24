class Base {
  constructor() { console.log(this.label()); }
  label(): string { return "base"; }
}
class Sub extends Base {
  tag = "tag";
  label(): string { return "sub " + this.tag; }
}
new Sub();
