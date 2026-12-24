function pad(text: string, width = text.length + 2): string {
  return text.padEnd(width, ".");
}
console.log(pad("ab"), pad("ab", 3));
