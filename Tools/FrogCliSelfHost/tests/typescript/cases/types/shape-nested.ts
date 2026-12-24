// The types that the fields hold meet too, whatever holds them.
interface Point { x: number; y: number; }
interface Line { from: Point; to: Point; marks: Point[]; }
class Spot { constructor(public x: number, public y: number) {} }
class Road { from = new Spot(0, 0); to = new Spot(3, 4); marks = [new Spot(1, 1)]; }
function length(line: Line): number {
  const dx = line.to.x - line.from.x;
  const dy = line.to.y - line.from.y;
  return Math.sqrt(dx * dx + dy * dy) + line.marks.length;
}
const road = new Road();
console.log(length(road));
road.marks.push(new Spot(2, 2));
console.log(length(road), length({ from: { x: 0, y: 0 }, to: { x: 1, y: 0 }, marks: [] }));
interface Node2 { value: number; next?: Node2; }
class Cell { next?: Cell; constructor(public value: number) {} }
const first = new Cell(1);
first.next = new Cell(2);
function sum(node: Node2 | undefined): number { return node ? node.value + sum(node.next) : 0; }
console.log(sum(first), sum({ value: 10, next: first }));
