let x: number | undefined = 5;
function clear() { x = undefined; }
if (x !== undefined) {
  clear();
  console.log(x);
}
