# Divide without crashing when the divisor is zero

Dividing by zero is the runtime error `FLET2002`, for Floats as well as Ints: no Infinity or NaN as in JavaScript. Check the divisor first.

Output:
```text
0.25 null
```

Not: `a / b` — fails when it runs: `FLET2002: Division by zero.`

Keywords: division by zero, divide by zero, Infinity, ZeroDivisionError, ArithmeticException, safe divide
