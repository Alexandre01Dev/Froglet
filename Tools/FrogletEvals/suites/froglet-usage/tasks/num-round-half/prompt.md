# Round halves (2.5, -2.5) the way you expect

`math.round` rounds a half away from zero: `2.5` to `3` and `-2.5` to `-3` (not .NET's half-to-even, not JavaScript's half-up). The `floor(x + 0.5)` trick rounds `-2.5` to `-2`.

Output:
```text
0.5 1
1.5 2
2.5 3
-2.5 -3
```

Not: `math.floor(x + 0.5)` — prints `-2.5 -2` where the example prints `-2.5 -3`.

Keywords: round half, half away from zero, banker's rounding, Math.round, rounding mode, .5, round
