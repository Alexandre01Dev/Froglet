let sum = 0;
function add(x: number): number {
  sum += x;
  return sum;
}
[1, 2].forEach(add);
console.log(sum);
