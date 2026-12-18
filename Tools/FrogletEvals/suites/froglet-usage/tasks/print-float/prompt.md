# Print a Float with its decimals (3.0, not 3)

`print` writes a Float in its shortest form, without a trailing `.0` or zeros: `3.0` prints `3` and `2.50` prints `2.5`. Use `toFixed(n)` to keep decimals.

Output:
```text
3.0 2.50
3 2.5 0.30000000000000004
```

Not: `print(whole, half)` — prints `3 2.5` where the example prints `3.0 2.50`.

Keywords: print float, 3.0, decimals, toFixed, %.1f, trailing zeros, double formatting
