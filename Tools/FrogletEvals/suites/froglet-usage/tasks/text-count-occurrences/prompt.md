# Count how many times a substring occurs

Loop with `indexOf` and continue after each match (matches do not overlap). The length difference after `replace(part, "")` counts characters, not matches, unless divided by `part.length`.

Output:
```text
2 2 0
```

Not: `text.length - text.replace(part, "").length` — prints `4 4 0` where the example prints `2 2 0`.

Keywords: count occurrences, count substring, str.count, matches, frequency, how many times, indexOf loop
