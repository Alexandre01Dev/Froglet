function show(ok: boolean): string {
  let label = ok ? "many" : undefined;
  if (label === undefined) return "none";
  label = "few";
  return label;
}
console.log(show(true), show(false));
