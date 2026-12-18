# Use the constant pi for the area and circumference of a circle

`math.PI` is a Float constant, 3.141592653589793; read it through the alias, as `math.PI`. A hand-typed 3.14 changes the third digit.

Signatures:
```froglet
module std.math
export const PI: Float
```

Output:
```text
3.141592653589793 78.53981633974483 3.141592653589793 62.83185307179586
```

Not: `3.14 * radius * radius` — prints `3.14 78.5 3.14 62.800000000000004` instead of `3.141592653589793 78.53981633974483 3.141592653589793 62.83185307179586`.

Keywords: pi, PI, Math.PI, math.pi, circle area, circumference, constant, std.math
