class Point { x = 1; }
export function here(): number {
  const a = { at: new Point() };
  return a.at.x;
}
