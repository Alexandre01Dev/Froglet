let previous: string | undefined = undefined;
let n = 0;
for (; n < 2; previous = "turn " + n) {
  console.log(previous);
  n += 1;
}
console.log(previous);
