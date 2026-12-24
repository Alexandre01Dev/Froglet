interface Drawn { draw(): string; readonly z?: number; }
interface Sized { width: number; height: number; }
interface Widget extends Drawn, Sized { id: string; }
abstract class View implements Widget {
  static made = 0;
  id: string;
  width = 10;
  abstract height: number;
  constructor(id: string) { View.made++; this.id = id + View.made; }
  abstract body(): string;
  get area(): number { return this.width * this.height; }
  draw() { return "[" + this.id + ":" + this.body() + "]"; }
}
class Label extends View {
  height = 1;
  text: string;
  constructor(text: string) { super("label"); this.text = text; this.width = text.length; }
  body() { return this.text; }
}
class Stack extends View {
  height = 0;
  z = 2;
  children: View[] = [];
  put(view: View): Stack { this.children.push(view); this.height += view.height; if (view.width > this.width) this.width = view.width; return this; }
  body() { return this.children.map((one) => one.draw()).join(""); }
}
function show(things: Drawn[]) { for (const one of things) console.log(one.draw(), one.z ?? -1); }
function space(one: Sized) { return one.width * one.height; }
const stack = new Stack("stack").put(new Label("hello")).put(new Label("a longer one"));
show([stack, new Label("x"), { draw: () => "free", z: 7 }]);
console.log(space(stack), stack.area, space({ width: 2, height: 3 }), View.made);
const widgets: Widget[] = [stack, { id: "w", width: 1, height: 1, draw() { return "w!"; } }];
console.log(widgets.map((w) => w.id + space(w) + w.draw().length).join(" "));
