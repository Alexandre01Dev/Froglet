type Level = "low" | "mid" | "high";
function level(n: number): Level { return n < 3 ? "low" : n < 7 ? "mid" : "high"; }
const all: Level[] = [level(1), level(5), level(9)];
console.log(all.join(" "), all.includes("mid"));
