# Take the first n elements, even when the list is shorter

A slice clamps its bounds and never fails, like Kotlin's `take(n)`: `xs[:3]` of a one-element list is that element. An index does not clamp.

Output:
```text
[5, 6, 7] [5]
```

Not: `for (i in 0..3) { out.add(xs[i]) }` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: take, first n, head, limit, xs[:n], slice clamps, prefix, top n
