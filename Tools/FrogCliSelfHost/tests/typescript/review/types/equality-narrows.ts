function same(wanted: string, given: string | undefined): string {
  if (given === wanted) return given.toUpperCase();
  if (undefined !== given) return given.toLowerCase();
  return "none";
}
console.log(same("ab", "ab"), same("ab", "XY"), same("ab", undefined));
