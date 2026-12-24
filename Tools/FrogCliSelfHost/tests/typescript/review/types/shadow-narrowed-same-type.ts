function show(x: number | undefined, more: (number | undefined)[]) {
  if (x !== undefined) {
    for (const x of more) console.log(x);
    console.log(x);
  }
}
show(1, [undefined, 2]);
