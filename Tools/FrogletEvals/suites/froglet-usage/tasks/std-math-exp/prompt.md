# Compute e to a power, for continuous growth

`math.exp(x)` is e to the power x, and `math.E` is e itself (2.718281828459045). Prefer `exp` to a hand-typed 2.718, which drifts as the exponent grows.

Signatures:
```froglet
module std.math
export const E: Float
export fun exp(x: Float): Float
export fun round(x: Float): Float
```

Output:
```text
1648.72 271.83 18.39
1 true 2.718281828459045
```

Not: `amount * math.pow(2.718, rate * years)` — prints `1648.64 271.8 18.4` instead of `1648.72 271.83 18.39`.

Keywords: exp, e, Math.exp, Euler, exponential, continuous compounding, math.E, std.math
