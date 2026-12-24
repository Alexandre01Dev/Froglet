function show(x: number | undefined, names: string[]) {
  if (x !== undefined) {
    for (const x of names) console.log(x);
    console.log(x + 1);
  }
}
show(1, ["a", "b"]);
