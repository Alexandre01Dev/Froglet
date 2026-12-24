abstract class Shape {
  abstract readonly name: string;
  protected sides = 0;
  constructor(protected unit: string = "cm") {}
  abstract area(): number;
  abstract grow(by: number, why?: string): Shape;
  abstract get corners(): number;
  describe(): string { return `${this.name}: ${this.area()} ${this.unit}2, ${this.corners} corners, ${this.sides}`; }
}
class Rect extends Shape {
  name = "rect";
  constructor(public w: number, public h: number) { super("mm"); this.sides = 4; }
  area() { return this.w * this.h; }
  grow(by: number) { return new Rect(this.w + by, this.h + by); }
  get corners() { return 4; }
}
class Square extends Rect {
  override name = "square";
  constructor(side = 2) { super(side, side); }
  override grow(by: number): Square { return new Square(this.w + by); }
}
class Dot extends Shape {
  readonly name = "dot";
  area() { return 0; }
  grow() { return this; }
  get corners() { return 0; }
}
const all: Shape[] = [new Rect(1, 2), new Square(), new Dot()];
for (const one of all) console.log(one.describe(), "/", one.grow(1, "because").describe());
console.log(new Square().grow(3).w, new Rect(1, 1).grow(1).h);
const biggest = all[0].area() > all[1].area() ? new Rect(9, 9) : new Dot();
console.log(biggest.describe());
