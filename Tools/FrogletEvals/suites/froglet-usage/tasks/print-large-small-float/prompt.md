# Print a very large or very small Float without an exponent

Very large and very small Floats print in .NET's exponent form (`1E+22`, `1E-05`); `toFixed(n)` writes the digits out.

Output:
```text
0.00001 10000000000000000000000
1E-05 1E+22
```

Not: `print(tiny, huge)` — prints `1E-05 1E+22` where the example prints `0.00001 10000000000000000000000`.

Keywords: scientific notation, exponent, 1E+22, 1E-05, toFixed, big float, small float, format
