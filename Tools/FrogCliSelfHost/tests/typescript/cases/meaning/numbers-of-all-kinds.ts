const nan = NaN, inf = Infinity, zero = 0;
console.log(nan === nan, nan !== nan, nan == nan, inf === inf, -inf, nan ? "yes" : "no", nan > 1, nan <= 1, !(nan > 1));
console.log(-0, 0 * -1, zero, `${-0}`, "" + -0, -0 === 0, Math.round(-0.4), [-0].join(), -zero);
console.log(1 / 0, -1 / 0, 0 / 0, nan / 0, 5 % 0, -4 % 2, 5.5 % 2, -7 % 3, 5 % inf);
console.log(Math.round(2.5), Math.round(-2.5), Math.round(0.49999999999999994), Math.round(4503599627370497), Math.round(-0.5), Math.round(1e300) === 1e300);
console.log(Math.trunc(-4.7), Math.trunc(4.7), Math.trunc(-0.2), Math.floor(-0.5), Math.ceil(-0.5), Math.abs(-3), Math.sqrt(-1), Math.sqrt(2));
console.log(Math.max(), Math.min(), Math.max(3), Math.max(1, 9, 3), Math.min(4, 2, 8, 1), Math.max(nan, 1), Math.min(1, nan), Math.max(-0, 0), Math.min(0, -0));
console.log(1 ** inf, 1 ** nan, nan ** 0, 2 ** 10, 2 ** -1, (-1) ** inf, (-8) ** (1 / 3), 2 ** 0.5);
console.log(0x1F, 0b101, 0o17, 1_000_000, .5, 5., 1e3, 1.5e-3, 2E2, 0xFFFFFFFFFFFFFFFF, 0x200000000000011);
console.log(1e999, -1e999, 1e400 === inf, 1e-999, 5e-324, 1.7976931348623157e308, 1.7976931348623159e308);
const big = 1e999;
console.log(big, big > 1e308, 1e21, 1e20, 123456789012345680000, 1e-6, 1e-7, 1.5e300, 0.1 + 0.2);
console.log(Math.PI, Math.E, Math.SQRT2, Math.LN2, Math.LN10, Math.LOG2E, Math.LOG10E, Math.SQRT1_2);
let min = Infinity, max = -Infinity;
for (const x of [3, -1, 4]) { if (x < min) min = x; if (x > max) max = x; }
console.log(min, max);
const opt = (n?: number): string => n ? "some " + n : "none";
console.log(opt(), opt(0), opt(nan), opt(2));
function count(max: number): number { let min = 0; min = Math.min(min, max); return Math.max(min, max); }
console.log(count(4), count(-4));
let r = 17; r %= 5; r **= 3; r /= 0; console.log(r);
console.log(+5, -(-5), - -5, +"".length, !0, !1);
