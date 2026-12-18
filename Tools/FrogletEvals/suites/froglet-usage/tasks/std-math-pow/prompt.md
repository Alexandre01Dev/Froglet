# Raise a number to a power, for compound interest

`math.pow(x, y)` returns x to the power y as a Float; Froglet has no `^` or `**` operator. Turn a percentage into a rate with Float division: `percent / 100` between Ints is 0.

Signatures:
```froglet
module std.math
export fun pow(x: Float, y: Float): Float
export fun round(x: Float): Float
```

Output:
```text
1628.89 257.5 80
1024 3 0.5
```

Not: `math.pow(1 + percent / 100, years)` — prints `1000 250 80` instead of `1628.89 257.5 80`.

Keywords: power, exponent, pow, Math.pow, **, ^, compound interest, std.math
