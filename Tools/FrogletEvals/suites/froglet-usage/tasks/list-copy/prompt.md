# Copy a list instead of sharing it

Assigning a list, or passing it, shares the same list. `xs[:]` (or `xs.clone()`) makes a copy whose changes the original does not see.

Output:
```text
[1, 2, 3] [1, 2, 3, 4]
```

Not: `var copy = original` — prints `[1, 2, 3, 4] [1, 2, 3, 4]` instead.

Keywords: copy, clone, duplicate, toList, toMutableList, slice copy, list(xs), spread, aliasing, reference
