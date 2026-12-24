type Level = "low" | "high";
function describe(level: Level): string {
  let current = level;
  current = "high";
  return use(current);
}
function use(level: Level): string { return "level " + level; }
console.log(describe("low"));
