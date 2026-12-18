# Read an index that may be out of range

An index past either end fails with `FLET2501`, and a negative index is valid (it counts from the end), so a safe read checks both `i >= 0` and `i < length`.

Output:
```text
20 0 0
```

Not: `if (i < xs.length) { return xs[i] }` — prints `20 0 30` instead.

Keywords: getOrNull, getOrElse, bounds check, out of range, index error, safe get, elementAtOrNull
