# Print aligned table rows

Pad every cell to its column width; a tab aligns only as far as the terminal's tab stops happen to fall.

Output:
```text
Ada    |36  |
Grace  |85  |
```

Not: `row[0] + "\t|" + row[1]` — prints `Ada	|36	|` where the example prints `Ada    |36  |`.

Keywords: table, align, columns, padEnd, ljust, format width, %-10s, tabular output
