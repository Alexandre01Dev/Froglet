# Round up with ceil, for the number of pages

`math.ceil(x)` gives the smallest integer not below x, as a Float. Divide as Floats first: `items / perPage` between Ints already dropped the last partial page.

Signatures:
```froglet
module std.math
export fun ceil(x: Float): Float
```

Output:
```text
5 4 0 1
```

Not: `items / perPage` — prints `4 4 0 0` instead of `5 4 0 1`.

Keywords: ceil, ceiling, round up, Math.ceil, pagination, page count, integer division, std.math
