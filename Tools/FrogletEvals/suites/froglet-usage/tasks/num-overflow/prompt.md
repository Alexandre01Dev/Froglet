# Detect integer overflow

`Int` is 64-bit and checked: a result out of range is the runtime error `FLET2003`, never a wrapped value as in Java or C. Catch it where it can happen.

Output:
```text
FLET2003 Integer arithmetic overflow.
```

Not: `big + 1` — fails when it runs: `FLET2003: Integer arithmetic overflow.`

Keywords: overflow, Int.MAX_VALUE, wrap around, checked arithmetic, Math.addExact, 64-bit, long, max int
