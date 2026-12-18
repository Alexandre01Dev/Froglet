# Parse a decimal number from a string

No `parseFloat` or `toDouble` either: read the digits into a Float and count the digits after the point. Text without a point has none, and dividing by a zero scale is a runtime error, not Infinity.

Output:
```text
39.98 1.5
```

Not: `return value / scale` — fails when it runs: `FLET2002: Division by zero.`

Keywords: parseFloat, toDouble, float(), Double.parseDouble, atof, string to float, decimal, parse number
