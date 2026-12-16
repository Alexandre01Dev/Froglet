# Take the first N characters of a string, even a short one

`substring` fails when the length runs past the end, unlike Python's `s[:n]` or Kotlin's `take(n)`: bound it with `min(n, text.length)`.

Output:
```text
Frog
Fr
```

Not: `text.substring(0, n)` — fails when it runs: `FLET3002: substring length must remain within the String bounds.`

Keywords: take, first n characters, prefix, left, truncate, s[:n], head, substring
