# Loop over the numbers from 1 to 5

`a..b` includes `a` and excludes `b`, so 1 to 5 is `1..6`. Kotlin's `1..5` stops at 4 here, and `..=`, `until` and `downTo` do not exist.

Output:
```text
1
2
3
4
5
```

Not: `for (i in 1..5)` — prints `1` / `2` / `3` / `4` instead.

Keywords: range, for loop, 1..n, until, rangeTo, range(1, 6), inclusive, exclusive, for i
