// Each turn of a loop has its own variables, also when a function keeps them.
const all: (() => number)[] = [];
for (let i = 0; i < 3; i++) all.push(() => i);
console.log(all.map((f) => f()).join(" "));

function make(): (() => string)[] {
  const made: (() => string)[] = [];
  for (let i = 0, name = "a"; i < 4; i++, name += "a") {
    if (i === 1) continue;
    made.push(() => name + i);
    i += 0;
  }
  return made;
}
for (const f of make()) console.log(f());

// The body changes its own copy, and the next turn starts from it.
const seen: (() => number)[] = [];
for (let i = 0; i < 6; i++) {
  seen.push(() => i);
  if (i === 2) i = 4;
}
console.log(seen.map((f) => f()).join(" "));

const later: (() => number)[] = [];
for (const x of [1, 2, 3]) {
  let twice = x * 2;
  later.push(() => twice++);
}
console.log(later[0](), later[0](), later[1]());

let k = 0;
const whiles: (() => number)[] = [];
while (k < 3) {
  const here = k;
  k++;
  if (here === 1) continue;
  whiles.push(() => here * 10 + k);
}
console.log(whiles.map((f) => f()).join(" "));

class Buttons {
  pressed: string[] = [];
  handlers: (() => void)[] = [];
  constructor(names: string[]) {
    for (let i = 0; i < names.length; i++) {
      this.handlers.push(() => { this.pressed.push(names[i] + i); });
    }
  }
}
const buttons = new Buttons(["ok", "no"]);
buttons.handlers.forEach((h) => h());
buttons.handlers[1]();
console.log(buttons.pressed.join(","));
