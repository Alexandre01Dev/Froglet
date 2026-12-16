# Use the tangent of an angle, for the height of a tree

`math.tan` takes radians, like every trigonometric function of `std.math`; there is no degree version.

Signatures:
```froglet
module std.math
export const PI: Float
export fun tan(x: Float): Float
export fun round(x: Float): Float
```

Output:
```text
20 5.77 8.66 0
```

Not: `distance * math.tan(degrees)` — prints `32.4 -64.05 1.6 0` instead of `20 5.77 8.66 0`.

Keywords: tan, tangent, Math.tan, angle, radians, height, trigonometry, std.math
