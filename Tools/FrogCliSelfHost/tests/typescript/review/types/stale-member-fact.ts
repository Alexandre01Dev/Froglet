interface Box { size?: number }
function show(a: Box, b: Box) {
  let box = a;
  if (box.size !== undefined) {
    box = b;
    console.log(box.size);
  }
}
show({ size: 1 }, {});
