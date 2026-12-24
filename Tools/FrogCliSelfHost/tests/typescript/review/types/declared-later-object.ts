class Line { text: string; constructor(text: string) { this.text = text; } }
function pick(long: boolean): string {
  let line: Line;
  if (long) { line = new Line("a long one"); } else { line = new Line("short"); }
  return line.text;
}
console.log(pick(true), pick(false));
