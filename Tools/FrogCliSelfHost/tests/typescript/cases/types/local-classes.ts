function build(): string {
  interface Part { size: number; tag?: string; }
  type Parts = Part[];
  class Piece implements Part {
    constructor(public size: number) {}
    twice() { return new Piece(this.size * 2); }
  }
  class Big extends Piece { tag = "big"; }
  const all: Parts = [new Piece(1), new Big(2).twice(), new Big(3), { size: 9 }];
  return all.map((one) => one.size + (one.tag ?? "-")).join(" ");
}
class Piece { size = "outer"; }
console.log(build(), new Piece().size);
const make = () => {
  class Piece { size = true; }
  return new Piece().size;
};
console.log(make());
if (make()) {
  class Inner { hi() { return "hi"; } }
  console.log(new Inner().hi());
}
