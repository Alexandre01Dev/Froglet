# Reject infinite and NaN results with isFinite

`math.isFinite(x)` is false for NaN and for both infinities; `std.math` functions return them instead of failing (`exp(1000.0)` is Infinity, `log(0.0)` is -Infinity).

Signatures:
```froglet
module std.math
export fun isFinite(x: Float): Bool
export fun isNaN(x: Float): Bool
export fun exp(x: Float): Float
export fun log(x: Float): Float
```

Output:
```text
2.5 out of range out of range out of range
```

Not: `if (math.isNaN(x))` — prints `2.5 Infinity -Infinity out of range` instead of `2.5 out of range out of range out of range`.

Keywords: isFinite, infinity, Infinity, Number.isFinite, math.isfinite, overflow, NaN, std.math
