type Level = "low" | "high";
function pick(level: Level, ok: boolean): Level {
  return ok ? level : "low";
}
console.log(pick("high", true), pick("high", false));
