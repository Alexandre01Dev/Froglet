# Trim only the start (left side) of a string

Only `trim()` exists: `trimStart()` is refused with `FLET1213: Undefined native method 'trimStart'.` Skip the leading spaces with a loop. `&&` short-circuits, so the `substring` never reads past the end.

Output:
```text
[frog  ]
```

Not: `text.trim()` — prints `[frog]` where the example prints `[frog  ]`.

Keywords: trimStart, lstrip, ltrim, trimLeft, leading spaces, left trim, TrimStart
