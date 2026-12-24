type Kind = "circle" | "square" | "line";
function area(kind: Kind, size: number): number {
  switch (kind) {
    case "circle": return 3 * size * size;
    case "square": return size * size;
    case "line": return 0;
  }
}
console.log(area("circle", 2), area("square", 3), area("line", 4));

function name(n: number): string {
  switch (n) {
    case 0:
      return "none";
    case 1: {
      const word = "one";
      return word;
    }
    case 2:
    case 3:
      return "few";
    default:
      return "many";
  }
}
console.log([0, 1, 2, 3, 4].map((n) => name(n)).join(" "));

// Falls through, with the default in the middle.
function steps(n: number): string {
  let out = "";
  switch (n) {
    case 1: out += "1";
    default: out += "d";
    case 2: out += "2"; break;
    case 3: out += "3";
  }
  return out;
}
console.log(steps(1), steps(2), steps(3), steps(4));

// `break` ends the switch, `continue` the turn of the loop.
for (let i = 0; i < 6; i++) {
  switch (i) {
    case 1: continue;
    case 2: if (i === 2) break; console.log("never"); break;
    case 3: { console.log("three"); }
    case 4: console.log("four or three"); if (i === 4) continue; break;
    default: console.log("other", i); break;
  }
  console.log("after", i);
}

let calls = 0;
function next(): number { calls++; return calls; }
switch (next()) {
  case next(): console.log("no"); break;
  case next() - 2: console.log("yes", calls); break;
  default: console.log("default", calls);
}
switch (3) {}
switch (true) {
  case calls > 10: console.log("big"); break;
  case calls > 2: console.log("middle"); break;
  default: console.log("small");
}
function inner(a: string, b: number): string {
  switch (a) {
    case "x":
      switch (b) {
        case 1: return "x1";
        case 2: break;
        default: return "x?";
      }
      return "x2";
    case "y":
      for (const c of [1, 2, 3]) { if (c === b) return "y" + c; if (c === 3) break; }
      break;
  }
  return "end";
}
console.log(inner("x", 1), inner("x", 2), inner("x", 3), inner("y", 2), inner("y", 9), inner("z", 1));
const maybe = (x?: string): string => {
  switch (x) {
    case undefined: return "nothing";
    case "": return "empty";
    default: return x + "!";
  }
};
console.log(maybe(), maybe(""), maybe("a"));
switch (0 / 0) { case 0 / 0: console.log("same"); break; default: console.log("NaN is not itself"); }
