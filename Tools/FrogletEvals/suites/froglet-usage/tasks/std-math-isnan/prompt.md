# Check whether a computation gave NaN

`math.isNaN(x)` is the only test: Froglet's `==` finds NaN equal to itself, so the `x != x` trick of other languages answers false.

Signatures:
```froglet
module std.math
export fun sqrt(x: Float): Float
export fun isNaN(x: Float): Bool
```

Output:
```text
4 no real root 1.4142135623730951
```

Not: `if (root != root)` — prints `4 NaN 1.4142135623730951` instead of `4 no real root 1.4142135623730951`.

Keywords: isNaN, NaN, not a number, Math.isNaN, math.isnan, x != x, invalid result, std.math
