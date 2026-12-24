interface Box {
  size: number;
}
const box: Box = { size: 12 };
let calls = 0;
function pick(): Box {
  calls += 1;
  return box;
}
pick().size /= 4;
console.log(calls, box.size);
