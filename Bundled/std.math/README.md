# std.math

`std.math` gives the elementary functions on Floats (square roots, trigonometry, exponentials and logarithms,
rounding) and the constants PI and E, with the same meaning on every backend: the virtual machine, typed IL, native
C and the web.

## Use it

```flet
include std.math as math;
```

## Example

```flet
include std.math as math;

fun distance(x1: Float, y1: Float, x2: Float, y2: Float): Float {
    return math.sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
}

fun degrees(radians: Float): Float {
    return radians * 180.0 / math.PI;
}

print(distance(0.0, 0.0, 3.0, 4.0));
print(degrees(math.atan2(1.0, 0.0)));
print(Int(math.round(2.5)));     // 3
```

## Functions

Every function takes and returns Floats; an Int argument widens to a Float, as for any Float parameter.

Constants:

| Name | Value |
|---|---|
| `PI` | 3.141592653589793, the Float nearest to pi |
| `E` | 2.718281828459045, the Float nearest to e |

Roots, powers and logarithms:

| Function | Answers |
|---|---|
| `sqrt(x)` | the square root, correctly rounded; NaN below zero (`sqrt(-0.0)` is -0.0) |
| `pow(x, y)` | x to the power y, as C's `pow`: `pow(x, 0.0)` and `pow(1.0, y)` are 1.0 even for a NaN; a negative base needs an integer exponent |
| `exp(x)` | e to the power x |
| `log(x)` | the natural logarithm: -Infinity at zero, NaN below it |
| `log10(x)` | the base-10 logarithm: `log10(1000.0)` is 3.0 |
| `hypot(x, y)` | the length of the vector (x, y), without overflow or underflow on the way |

Trigonometry, in radians:

| Function | Answers |
|---|---|
| `sin(x)`, `cos(x)`, `tan(x)` | the sine, cosine and tangent |
| `atan2(y, x)` | the angle, from -PI to PI, of the point (x, y) seen from the origin |

Rounding and sign:

| Function | Answers |
|---|---|
| `abs(x)` | x without its sign |
| `floor(x)` | the largest integer not above x, as a Float: `floor(-2.5)` is -3.0 |
| `ceil(x)` | the smallest integer not below x, as a Float |
| `round(x)` | the nearest integer as a Float, a half rounded away from zero: `round(2.5)` is 3.0, `round(-2.5)` is -3.0 |

`Int(math.round(x))` is the nearest Int. `round` follows C, not .NET's default banker's rounding nor JavaScript's
`Math.round` (which gives -2 for -2.5).

Checks:

| Function | Answers |
|---|---|
| `isNaN(x)` | whether x is NaN (Froglet's `==` finds NaN equal to itself, so `x != x` does not tell) |
| `isFinite(x)` | whether x is neither NaN nor infinite |

## Results on every backend

The functions follow IEEE 754 as C's `math.h` and JavaScript's `Math` do: nothing fails, a NaN argument gives NaN.
`sqrt`, `abs`, `floor`, `ceil`, `round`, `isNaN` and `isFinite` are exact, so every backend gives the same bits. The
others use the platform's math library (.NET on the virtual machine and typed IL, the C library natively, the
browser's `Math` on the web): within an ulp of the true value, and two backends may differ in the last bit.

## Capabilities

None.

`std.math` is Froglet source over a small native module, `nativemath`, which the package keeps internal: include
`std.math`, not `nativemath`.
