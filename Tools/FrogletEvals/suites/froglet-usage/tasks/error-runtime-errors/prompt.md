# Catch built-in run-time errors (index, division by zero)

Run-time failures such as an index out of range (`FLET2501`), a missing map key (`FLET2502`) or a division by zero (`FLET2002`) are ordinary `Error`s that `catch` can handle, with a stable code.

Output:
```text
3 FLET2002: Division by zero.
b FLET2501
```

Not: checking only `index < 0` instead of catching — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: IndexOutOfBounds, ZeroDivisionError, ArithmeticException, runtime error, error codes, KeyError
