# Round a Float to the nearest Int

`Int(math.round(x))` is the nearest Int, a half going away from zero: 2.5 gives 3 and -2.5 gives -3 (C's round, not banker's rounding nor JavaScript's Math.round).

Signatures:
```froglet
module std.math
export fun round(x: Float): Float
```

Output:
```text
3 -3 2 -1 7
```

Not: `Int(x + 0.5)` — prints `3 -2 2 0 7` instead of `3 -3 2 -1 7`.

Keywords: round, Math.round, nearest integer, half away from zero, rint, rounding, std.math
