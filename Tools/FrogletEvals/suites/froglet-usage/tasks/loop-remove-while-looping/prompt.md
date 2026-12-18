# Remove elements of a list while walking it

Walk the indexes with a `while` and advance only when nothing was removed; a `for` over `0..length` keeps the first length and runs past the shrunk list.

Output:
```text
[1, 5]
```

Not: `for (i in 0..xs.length) { if (...) { xs.removeAt(i) } }` — fails at run time with `FLET2501: List index must be an Int within bounds.`

Keywords: remove while iterating, removeIf, iterator.remove, delete in loop, filter in place, while index
