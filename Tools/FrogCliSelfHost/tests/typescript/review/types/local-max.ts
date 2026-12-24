const xs = [3, 9, 4];
function best(): number {
  const max = Math.max(1, 2);
  return Math.max(max, 3);
}
console.log(best(), xs.length);
