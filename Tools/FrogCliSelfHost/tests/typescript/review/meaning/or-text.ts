function label(name: string): string {
  return name || "none";
}
console.log(label(""), label("tea"));
