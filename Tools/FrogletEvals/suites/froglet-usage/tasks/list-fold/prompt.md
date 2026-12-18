# Combine all elements into one value (fold, reduce)

`fold(initial, f)` starts from `initial` and calls `f(accumulator, element)` for every element; `reduce(f)` starts from the first element unchanged, so it is not the same when `f` transforms the element.

Output:
```text
13
23
```

Not: `xs.reduce((acc, x) -> acc + x * x)` for a sum of squares — prints `11` / `23` instead.

Keywords: fold, reduce, aggregate, accumulate, inject, foldLeft, functools.reduce, Aggregate
