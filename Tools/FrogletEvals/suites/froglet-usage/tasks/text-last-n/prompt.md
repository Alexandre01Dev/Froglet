# Take the last N characters of a string

Start at `text.length - n`, bounded by 0. A negative start does not count from the end as JavaScript's `slice(-3)` does: it fails when it runs.

Output:
```text
pdf
ok
```

Not: `text.substring(-n)` — fails when it runs: `FLET3002: substring start must be within the String bounds.`

Keywords: takeLast, last n characters, suffix, right, slice(-n), s[-n:], tail, end of string
