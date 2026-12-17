# std.math

Source: Bundled/std.math/project.pad. Square roots, trigonometry, exponentials, rounding, PI and E, the same on every backend. Modules: `std.math`. Tiers: vm, il, c, web.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Mathematics/StandardMathModule.cs (Froglet.StandardLibrary.Mathematics.StandardMathModule: the Froglet text it generates, exported declarations):

- `const PI: Float = 3.141592653589793`: π, the ratio of a circle's circumference to its diameter: the Float nearest to it, 3.141592653589793. Examples: `module-include-all`, `std-math-atan2`.
- `const E: Float = 2.718281828459045`: e, the base of the natural logarithm: the Float nearest to it, 2.718281828459045. Examples: `std-math-log`, `std-math-exp`.
- `fun sqrt(x: Float): Float`: The square root of x, correctly rounded; NaN when x is below zero (sqrt(-0.0) is -0.0). Examples: `num-nan`, `num-square-root`.
- `fun sin(x: Float): Float`: The sine of x, in radians. Examples: `std-math-sin-cos`.
- `fun cos(x: Float): Float`: The cosine of x, in radians. Examples: `std-math-sin-cos`.
- `fun tan(x: Float): Float`: The tangent of x, in radians. Examples: `std-math-tan`.
- `fun atan2(y: Float, x: Float): Float`: The angle in radians, from -PI to PI, of the point (x, y) seen from the origin: atan2(1.0, 0.0) is PI / 2. Examples: `std-math-atan2`.
- `fun exp(x: Float): Float`: e raised to the power x. Examples: `std-math-isfinite`, `std-math-exp`.
- `fun log(x: Float): Float`: The natural logarithm of x: -Infinity at zero, NaN below it. Examples: `std-math-isfinite`, `std-math-log`.
- `fun log10(x: Float): Float`: The base-10 logarithm of x: log10(1000.0) is 3.0; -Infinity at zero, NaN below it. Examples: `std-math-log10`.
- `fun pow(x: Float, y: Float): Float`: x raised to the power y, as C's pow: pow(x, 0.0) and pow(1.0, y) are 1.0 even for a NaN, pow(-8.0, 1.0 / 3.0) is NaN (a negative base needs an integer exponent). Examples: `module-include-all`, `std-math-hypot`.
- `fun hypot(x: Float, y: Float): Float`: The length of the vector (x, y), sqrt(x * x + y * y) without overflow or underflow on the way; Infinity when either is infinite, even with a NaN. Examples: `std-math-hypot`.
- `fun abs(x: Float): Float`: x without its sign: abs(-2.5) is 2.5, abs(-0.0) is 0.0. An Int argument gives a Float. Examples: `num-float-compare`, `std-math-abs`.
- `fun floor(x: Float): Float`: The largest integer not above x, as a Float: floor(-2.5) is -3.0. Examples: `num-floor-ceil`, `module-import-names`.
- `fun ceil(x: Float): Float`: The smallest integer not below x, as a Float: ceil(-0.5) is -0.0. Examples: `num-floor-ceil`, `std-math-ceil`.
- `fun round(x: Float): Float`: The integer nearest x, as a Float, a half rounded away from zero (C's round): round(2.5) is 3.0, round(-2.5) is -3.0, round(-0.4) is -0.0. Int(math.round(x)) is the nearest Int. Examples: `num-round-half`, `num-round-to-decimals`.
- `fun isNaN(x: Float): Bool`: Whether x is NaN (Froglet's == finds NaN equal to itself, so x != x does not tell). Examples: `num-nan`, `std-math-isnan`.
- `fun isFinite(x: Float): Bool`: Whether x is neither NaN nor infinite. Examples: `std-math-isfinite`.

Include, as the examples write it: `import std.math.{floor, ceil}`, `include std.math`, `include std.math as math`.

## Example

Example `num-round-half` (Tools/FrogletEvals/suites/froglet-usage/tasks/num-round-half): Round halves (2.5, -2.5) the way you expect. Its output is checked by `verify`.

```froglet
include std.math as math

for (x in [0.5, 1.5, 2.5, -2.5]) {
    print(x, math.round(x))
}
```

Output:

```text
0.5 1
1.5 2
2.5 3
-2.5 -3
```

Other examples that include it: `num-nan`, `num-round-to-decimals`, `num-square-root`, `num-round-to-int`, `num-floor-ceil`, `module-include-all`, `num-float-compare`, `std-math-round`, `std-math-ceil`, `std-math-hypot`, `module-import-names`, `std-math-log10`, `std-math-floor`, `std-math-isfinite`, `std-math-atan2`, `module-include-alias`, `std-math-isnan`, `std-math-pi`, `std-math-sqrt`, `std-math-abs` and 8 more.
