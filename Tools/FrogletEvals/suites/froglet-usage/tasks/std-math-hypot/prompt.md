# Measure the length of a vector without overflow

`math.hypot(x, y)` is `sqrt(x * x + y * y)` computed without overflow: with huge coordinates the squares alone would reach Infinity.

Signatures:
```froglet
module std.math
export fun hypot(x: Float, y: Float): Float
export fun pow(x: Float, y: Float): Float
```

Output:
```text
5 13 4.9999999999999995E+200
```

Not: `math.sqrt(x * x + y * y)` — prints `5 13 Infinity` instead of `5 13 4.9999999999999995E+200`.

Keywords: hypot, Math.hypot, vector length, magnitude, norm, overflow, distance, std.math
