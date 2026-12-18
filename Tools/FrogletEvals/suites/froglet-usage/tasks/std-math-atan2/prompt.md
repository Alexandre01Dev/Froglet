# Get the angle of a vector with atan2

`math.atan2(y, x)` takes y first, as in C, Java and Python, and returns radians from -PI to PI. Swapping the arguments mirrors the angle around the diagonal.

Signatures:
```froglet
module std.math
export const PI: Float
export fun atan2(y: Float, x: Float): Float
```

Output:
```text
0 90 180 -90 45
```

Not: `math.atan2(x, y)` — prints `90 0 -90 180 45` instead of `0 90 180 -90 45`.

Keywords: atan2, arctangent, Math.atan2, angle of a vector, heading, direction, polar, std.math
