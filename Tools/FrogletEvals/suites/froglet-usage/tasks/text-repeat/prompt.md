# Repeat a string N times

`"ab" * 3` and `"ab".repeat(3)` do it (text-repeat-method). By hand: `resize` a List with the text, then `join()` it. A loop over `1..times` runs `times - 1` times, because a range excludes its end.

Output:
```text
ababab
[]
```

Not: `for (i in 1..times)` — prints `abab` where the example prints `ababab`.

Keywords: repeat, multiply string, str * n, times, replicate, String.repeat, duplicate
