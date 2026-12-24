const xs = [1, 2, 3];
xs.length = 0;
xs.push(9);
console.log(xs.length, xs.join(" "));
