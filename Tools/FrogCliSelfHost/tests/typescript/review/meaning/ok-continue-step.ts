let seen = "";
for (let i = 0; i < 6; i += 1) {
  if (i === 1) continue;
  let j = 0;
  while (j < 3) {
    j += 1;
    if (j === 2) continue;
    seen += j;
  }
  if (i === 4) break;
  if (i % 2 === 0) {
    const mark = "x";
    seen += mark;
    continue;
  }
  seen += "|";
}
console.log(seen);
