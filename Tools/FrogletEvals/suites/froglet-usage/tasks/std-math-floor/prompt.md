# Round down with floor, for the grid cell of a position

`math.floor(x)` gives the largest integer not above x, as a Float; wrap it in `Int(...)` for an Int. `Int(x)` alone truncates toward zero, which is wrong for negative positions.

Signatures:
```froglet
module std.math
export fun floor(x: Float): Float
```

Output:
```text
2 -1 -1 0 0
```

Not: `Int(position / cellSize)` — prints `2 0 -1 0 0` instead of `2 -1 -1 0 0`.

Keywords: floor, round down, Math.floor, truncate, grid cell, tile index, negative numbers, std.math
