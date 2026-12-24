interface P {
  x: number;
}
const a: P = { x: 1 };
const b: P = { x: 1 };
const c = a;
console.log(a === b, a === c, [a].includes(b), [a].includes(c), [0 / 0].includes(0 / 0));
