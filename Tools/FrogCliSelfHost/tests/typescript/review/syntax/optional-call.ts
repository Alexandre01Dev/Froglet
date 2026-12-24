function visit(value: number, seen?: (x: number) => void): void {
  seen?.(value);
  console.log("visited", value);
}
visit(2, (x) => { console.log("saw", x); });
visit(1);
