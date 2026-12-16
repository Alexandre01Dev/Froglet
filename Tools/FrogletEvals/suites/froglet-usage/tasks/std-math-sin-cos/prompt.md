# Find a point on a circle with sine and cosine

`math.sin` and `math.cos` take radians; convert degrees with `degrees * math.PI / 180.0` first.

Signatures:
```froglet
module std.math
export const PI: Float
export fun sin(x: Float): Float
export fun cos(x: Float): Float
export fun round(x: Float): Float
```

Output:
```text
(2, 0) (1.732, 1) (0, 2) (-2, 0)
```

Not: `math.cos(degrees)` — prints `(2, 0) (0.309, -1.976) (-0.896, 1.788) (-1.197, -1.602)` instead of `(2, 0) (1.732, 1) (0, 2) (-2, 0)`.

Keywords: sin, cos, sine, cosine, Math.sin, Math.cos, radians, degrees, trigonometry, std.math
