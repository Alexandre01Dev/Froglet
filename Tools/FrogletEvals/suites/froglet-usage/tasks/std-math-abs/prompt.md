# Compare two Floats within a tolerance with abs

`math.abs(x)` returns x without its sign, always as a Float (an Int argument widens). Compare `abs(a - b)` with the tolerance: a plain difference is negative half the time.

Signatures:
```froglet
module std.math
export fun abs(x: Float): Float
```

Output:
```text
true false false false
3 2.5
```

Not: `a - b <= tolerance` — prints `true true false false` instead of `true false false false`.

Keywords: abs, absolute value, Math.abs, fabs, tolerance, epsilon, almost equal, float comparison, std.math
