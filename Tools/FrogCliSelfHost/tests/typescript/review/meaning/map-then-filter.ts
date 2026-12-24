const out = [1, 2]
  .map((x) => {
    console.log("map", x);
    return x * 2;
  })
  .filter((x) => {
    console.log("filter", x);
    return x > 2;
  });
console.log(out.join());
