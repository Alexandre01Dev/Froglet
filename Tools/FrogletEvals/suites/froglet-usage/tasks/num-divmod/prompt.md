# Split a quantity into quotient and remainder (minutes and seconds)

`/` on two Ints keeps the whole part and `%` the remainder; dividing by `60.0` gives a Float, as JavaScript's `/` always does.

Output:
```text
2 min 5 s
```

Not: `totalSeconds / 60.0` — prints `2.0833333333333335 min 5 s` where the example prints `2 min 5 s`.

Keywords: divmod, quotient, remainder, modulo, %, integer division, minutes seconds, floorDiv
