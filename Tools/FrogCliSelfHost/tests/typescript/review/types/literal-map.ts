type Level = "low" | "high";
const all: Level[] = ["low", "high", "low"];
const doubled: Level[] = all.map((one) => one);
console.log(doubled.join(" "));
