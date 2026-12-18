# Wrap a negative number into a range (positive modulo)

`%` takes the sign of the left side, as in C, Java and JavaScript (not Python): `-7 % 3` is `-1`. Add `n` and take `%` again to land in `0..n`.

Output:
```text
-1 2 1 4
```

Not: `i % n` — prints `-1 -1 1 -1` where the example prints `-1 2 1 4`.

Keywords: modulo, mod, remainder, negative, wrap around, floorMod, rem_euclid, %, circular index
