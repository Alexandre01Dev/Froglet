# Match on the fields of a record

A record pattern names the fields to test (`x: 0`) or to bind (`y`); arms are tried in order, so the most specific pattern goes first. A general arm placed earlier silently takes its cases.

Output:
```text
origin
on the y axis at 5
on the x axis at 7
elsewhere
```

Not: `Spot { x: 0, y }` before `Spot { x: 0, y: 0 }` — prints `on the y axis at 0` instead of `origin`

Keywords: pattern matching, destructuring, record pattern, match, when, switch, deconstruct
