// Object types between values: results, parameters, fields, conditions.
interface Point { x: number; y: number }
interface Shape { area(): number; center: Point; label?: string }
class Rect implements Shape {
  center: Point; w: number; h: number; label?: string;
  constructor(x: number, y: number, w: number, h: number) { this.center = { x: x + w / 2, y: y + h / 2 }; this.w = w; this.h = h; }
  area() { return this.w * this.h; }
}
class Disc { center: Point; r: number; constructor(center: Point, r: number) { this.center = center; this.r = r; } area() { return this.r * this.r * 3; } }
function far(a: Point, b: Point): number { return Math.abs(a.x - b.x) + Math.abs(a.y - b.y); }
function biggest(shapes: Shape[]): Shape | undefined {
  let best: Shape | undefined;
  for (const shape of shapes) { if (!best || shape.area() > best.area()) best = shape; }
  return best;
}
const shapes: Shape[] = [new Rect(0, 0, 2, 3)];
shapes.push({ area: () => 1, center: { x: 0, y: 0 }, label: "dot" });
shapes.push(new Rect(4, 4, 2, 6));
const big = biggest(shapes);
console.log(big === shapes[2], big?.area(), biggest([]) === undefined);
for (const shape of shapes) { shape.label = shape.label ?? "s" + shape.area(); shape.center.x += 1; }
console.log(shapes.map((one) => one.label + "@" + one.center.x + "," + one.center.y).join(" "));
let total = 0;
for (let i = 1; i < shapes.length; i++) total += far(shapes[i - 1].center, shapes[i].center);
console.log(total, shapes.filter((one) => one.label !== undefined && one.label.length > 2).length);
function measure(it: { area(): number; center: Point }): number { return it.area() + it.center.x; }
console.log(measure(new Disc({ x: 5, y: 5 }, 2)), measure(shapes[0]), biggest([shapes[0], shapes[1]])?.label ?? "none");
