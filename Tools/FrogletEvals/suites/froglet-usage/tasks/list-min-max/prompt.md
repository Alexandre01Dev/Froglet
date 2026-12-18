# Find the smallest and largest value of a list

`min(list)` and `max(list)` fail on an empty list; the chain forms `xs.min()` and `xs.max()` answer an `Int?` that is null when it is empty.

Output:
```text
-3 25
0 0
```

Not: `min(none)` on an empty list — fails at run time with `FLET2507: min() requires a non-empty collection.`

Keywords: min, max, minimum, maximum, minOrNull, maxOrNull, smallest, largest, Math.max, empty list
