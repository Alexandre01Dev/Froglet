# Join a list of numbers into a string

`join` takes only Strings: convert each number with `map(s -> str(s))` first. A `List<Int>` passed to `join` compiles but fails when it runs.

Output:
```text
90 | 72 | 85
```

Not: `scores.join(" | ")` — fails when it runs: `FLET3002: join expects a List of Strings.`

Keywords: join numbers, joinToString, map str, list to string, implode, comma separated
