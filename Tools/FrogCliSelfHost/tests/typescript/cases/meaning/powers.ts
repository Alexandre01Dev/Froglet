// The last digits of a power are those of Node, which are not those of the C library.
const bases = [10, 5, 1.05, 0.7, 7, 1.1, 1.0125, 2, 3, 100, 0.3, 16, 1e-5, 1e100];
for (const x of bases) console.log(x, x ** 2, x ** 3, x ** -5, x ** 10, x ** 0.5, x ** 1.5, x ** (1 / 3), x ** -2.5);
console.log(10 ** -5, 10 ** -10, 10 ** 21, 10 ** 308, 2 ** 53, 2 ** -1074, 2 ** 1023, 2 ** 1024, 2 ** -1075, 7 ** 0);
console.log((-2) ** 3, (-2) ** 2, (-8) ** (1 / 3), (-0) ** 3, (-0) ** -3, 0 ** -1, 0 ** 0, (-1) ** 1e20, (-1) ** 0.5, 1 ** Infinity, (-1) ** -Infinity);
console.log(2 ** Infinity, 0.5 ** Infinity, 2 ** -Infinity, 0.5 ** -Infinity, Infinity ** -1, (-Infinity) ** 3, (-Infinity) ** 2, NaN ** 0, NaN ** 1, 2 ** NaN);
console.log(1.0000000001 ** 3e9, 0.9999999999 ** 5e9, 1.0000000001 ** 1e20, 1.5 ** 1700, 1.5 ** 1800, 0.1 ** 320, 1e300 ** 1e10, 3e-310 ** 0.9);
let money = 1000;
for (let year = 1; year <= 3; year++) { money *= 1.035 ** year; console.log(money); }
money **= 1.1; money **= -1; console.log(money, 1000 * (1 + 0.05 / 12) ** 120);
