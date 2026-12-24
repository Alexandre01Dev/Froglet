class Bus {
  private hands: ((text: string) => void)[] = [];
  heard: string[] = [];
  count = 0;
  on(hand: (text: string) => void) { this.hands.push(hand); return this; }
  say(text: string) { for (const hand of this.hands) hand(text); this.count += this.hands.length; }
  watch() { this.on((text) => { this.heard.push(text); const inner = () => { this.count += 100; }; inner(); }); }
}
const bus = new Bus();
bus.watch();
const own: string[] = [];
bus.on((text) => { own.push(text + "!"); });
bus.say("a"); bus.say("b");
console.log(bus.heard.join(), own.join(), bus.count);
class Maker { private n = 0; make() { return () => { this.n += 1; return this.n; }; } }
const maker = new Maker(), one = maker.make(), two = maker.make();
one(); two();
console.log(one());
function later(): Late { return new Late(3); }
class Late { v: number; constructor(v: number) { this.v = v; } next(): Late { return new Late(this.v + 1); } }
console.log(later().next().next().v);
