# Raise an integer to a power

There is no `**` or `^` operator (`2 ** 10` is refused with `FLET1102: Expected an expression, found '*'.`); multiply in a loop (or use `math.pow`, which gives a Float). The loop runs over `0..exponent`, which excludes `exponent`.

Output:
```text
1024 1
```

Not: `for (i in 1..exponent)` — prints `512 1` where the example prints `1024 1`.

Keywords: power, pow, exponent, **, ^, Math.pow, square, cube, integer power
