# Compare two Floats for equality

`0.1 + 0.2 == 0.3` is false; compare the difference with a small tolerance. There is no exponent notation (`1e-9` is refused with `FLET1101: Expected ';' or a line break between statements.`), so write the tolerance out.

Output:
```text
true false
```

Not: `a == b` — prints `false false` where the example prints `true false`.

Keywords: float equality, epsilon, tolerance, approximately equal, isClose, 0.1 + 0.2, floating point compare
