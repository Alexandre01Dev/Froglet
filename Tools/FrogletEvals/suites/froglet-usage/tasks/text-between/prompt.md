# Extract the text between two markers

Find both markers with `indexOf`, then take `close - open - 1` characters after the opening one. Passing `close` as the second argument treats it as a length.

Output:
```text
boss
```

Not: `line.substring(open + 1, close)` — prints `boss] ready` where the example prints `boss`.

Keywords: between, extract, substringBetween, brackets, markers, parse, delimiters, indexOf
