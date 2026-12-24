function show(names?: string[]): string {
  return names?.map((name) => name.toUpperCase()).join(" ") ?? "nobody";
}
console.log(show(["a", "b"]), show());
