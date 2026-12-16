# Convert a number to a string

`str(n)` and `String(n)` give the text `print` shows; numbers have no `toString()` method: `n.toString()` is refused with `FLET1213: Undefined native method 'toString'.` A Float shows without useless zeros, so `2.50` becomes `2.5`.

Output:
```text
42/2.5 2 3
```

Not: `"" + value` — fails when it runs: `FLET2001: Operator '+' requires numeric operands, found String and Integer.`

Keywords: toString, str, String(), number to string, int to string, convert, format number, itoa
