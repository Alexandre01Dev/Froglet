# Show a number with a fixed number of decimals

`x.toFixed(n)` returns a String with exactly `n` decimals; `print` and `str` drop trailing zeros. It rounds the exact binary value, so `2.675`, stored just below, gives `2.67`.

Output:
```text
3.10 4
0.667 5.0 2.67
```

Not: `str(price)` — prints `3.1 3` where the example prints `3.10 4`.

Keywords: toFixed, format decimals, %.2f, String.format, round to 2 decimals, two decimal places, f-string :.2f
