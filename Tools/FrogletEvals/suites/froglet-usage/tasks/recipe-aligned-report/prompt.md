# Print a text report with aligned columns

Pad each cell to its column's width with a small helper: Strings have no `padStart` or `padEnd` (FLET1213). Right-align numbers, left-align names, and measure the widest cell first.

Output:
```text
[Item      |   Qty]
[Lily pads |    12]
[Flies     |  3400]
[Moss      |     7]
```

Not: `var width = 4 without measuring the names` — prints `[Item |   Qty]` instead of `[Item      |   Qty]`.

Keywords: aligned columns, table, padding, padStart, padEnd, ljust, rjust, String.format, printf, report
