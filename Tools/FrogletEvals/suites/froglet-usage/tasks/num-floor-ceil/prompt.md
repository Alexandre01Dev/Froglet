# Round down (floor) and up (ceil)

`math.floor` and `math.ceil` return Floats and go toward minus and plus infinity; `Int(x)` goes toward zero, so it is not a floor for negative numbers.

Output:
```text
2 3 -3 -2
-3
```

Not: `Int(-2.5)` — prints `2 3 -2 -1` where the example prints `2 3 -3 -2`.

Keywords: floor, ceil, ceiling, round down, round up, Math.floor, truncate, std.math
