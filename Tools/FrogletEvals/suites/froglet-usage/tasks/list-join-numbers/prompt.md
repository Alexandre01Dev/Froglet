# Join a list of numbers into a string

`join` only accepts a list of Strings, and that is checked when it runs: turn the numbers into text with `map` first.

Output:
```text
3 + 8 + 1
3pt, 8pt, 1pt
```

Not: `scores.join(" + ")` on a `List<Int>` — fails at run time with `FLET3002: join expects a List of Strings.`

Keywords: joinToString, join numbers, map to string, str, toString, implode, format list
