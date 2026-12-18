# Switch on a string value

`match` compares a String with literal arms and needs a `_` arm; the comparison is exact, so normalize the case first.

Output:
```text
moving moving unknown: jump
```

Not: `match (command)` — prints `moving unknown: Go unknown: jump` where the example prints `moving moving unknown: jump`.

Keywords: switch, match, when, case, string switch, pattern matching, dispatch on string
