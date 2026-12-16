# Compute a square root, for the distance between two points

`math.sqrt` takes a Float and returns a Float; `include std.math as math` reaches it. Write `math.sqrt(x)`, not a power of `1 / 2`: between two Ints, `/` divides as integers.

Signatures:
```froglet
module std.math
export fun sqrt(x: Float): Float
```

Output:
```text
5 1.4142135623730951 5
```

Not: `math.pow(dx * dx + dy * dy, 1 / 2)` — prints `1 1 1` instead of `5 1.4142135623730951 5`.

Keywords: square root, sqrt, Math.sqrt, distance, Pythagoras, std.math, euclidean
