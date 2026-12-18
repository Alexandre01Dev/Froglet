# Take a natural logarithm, for a growth rate

`math.log(x)` is the natural logarithm (base e): -Infinity at zero, NaN below it, never an error. Convert Ints to Float before dividing them, or the ratio is truncated first.

Signatures:
```froglet
module std.math
export fun log(x: Float): Float
export fun round(x: Float): Float
```

Output:
```text
0.0916 0 -0.6931
0 1 -Infinity
```

Not: `math.log(end / start) / years` — prints `0.0693 0 -Infinity` instead of `0.0916 0 -0.6931`.

Keywords: log, ln, natural logarithm, Math.log, math.log, growth rate, std.math
