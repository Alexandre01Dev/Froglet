function or(n?: number): number { return n ?? 2 + 3; }
console.log(2 ** 3 ** 2, (-2) ** 2, 2 ** -1, -(2 ** 2), 2 * 3 ** 2);
console.log(10 - 4 - 3, 100 / 10 / 5, 2 + 3 * 4 % 5, 7 % 4 * 2, - -3, 1 - - -1, +-4, 3- -2);
console.log(or(), or(1), 1 + 1 === 2 && 3 > 2 === true, true || false && false, !false === true);
const n = 2;
console.log(n > 1 ? n > 2 ? "a" : "b" : "c", "" + 1 + 2, 1 + 2 + "");
