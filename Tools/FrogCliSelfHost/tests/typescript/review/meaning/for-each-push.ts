const xs = [1, 2, 3];
xs.forEach((x) => {
  if (xs.length < 8) xs.push(x * 10);
});
console.log(xs.join());
