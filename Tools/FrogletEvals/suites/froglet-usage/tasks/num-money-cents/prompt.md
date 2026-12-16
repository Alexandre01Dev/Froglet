# Add money amounts without Float errors

Floats are binary: `0.1 + 0.2` is `0.30000000000000004`. Keep amounts in integer cents and format them with `toFixed(2)` at the end.

Output:
```text
true 0.30
```

Not: `Float dollars = 0.1 + 0.2` — prints `false 0.30000000000000004` where the example prints `true 0.30`.

Keywords: money, currency, cents, BigDecimal, decimal, 0.1 + 0.2, floating point error, precision
