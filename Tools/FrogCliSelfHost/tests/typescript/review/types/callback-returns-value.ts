const out: number[] = [];
[1, 2, 3].forEach((x) => {
  if (x === 2) return out.push(20);
  return out.push(x);
});
console.log(out.join(" "));
