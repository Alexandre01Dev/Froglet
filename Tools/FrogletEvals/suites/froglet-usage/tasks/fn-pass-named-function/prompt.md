# Pass a named function as an argument

Write the function's name without parentheses: `applyAll(values, double)`. There is no `::` reference syntax, and `double()` would call it.

Output:
```text
[2, 4, 6] [1, 2, 3]
42
```

Not: `applyAll([1], ::double)` — refused with `FLET1102: Expected an expression, found ':'.`; not an `applyAll` that writes the results back into `values` — prints `[2, 4, 6] [2, 4, 6]` instead of `[2, 4, 6] [1, 2, 3]`

Keywords: function reference, method reference, ::, pass function, first-class function, callback
