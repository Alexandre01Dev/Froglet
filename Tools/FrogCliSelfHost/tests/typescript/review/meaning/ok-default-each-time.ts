let made = 0;
function next(): number {
  made += 1;
  return made;
}
function take(n = next()): number {
  return n;
}
console.log(take(), take(9), take(), made);
