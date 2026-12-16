# Print a record with its field names

`print` shows a record as `Point(1, 2)`: its values only, not Kotlin's `Point(x=1, y=2)`. Interpolate the fields for names.

Output:
```text
Point(x=1, y=2)
Point(1, 2)
```

Not: `print(p)` — prints `Point(1, 2)` where the example prints `Point(x=1, y=2)`.

Keywords: print record, data class toString, struct, field names, debug print, dataclass repr
