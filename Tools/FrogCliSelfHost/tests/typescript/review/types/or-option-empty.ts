function show(x: string | undefined, n: number | undefined) {
  console.log(x || "none");
  console.log(n || 10);
}
show("", 0);
show(undefined, undefined);
show("a", 3);
