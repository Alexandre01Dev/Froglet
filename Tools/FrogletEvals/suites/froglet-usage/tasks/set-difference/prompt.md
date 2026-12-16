# Remove from a set the values another set holds

Build the difference with `filter`: removing from a set while a `for` walks it stops the program, as for every collection.

Output:
```text
Set{1} Set{1, 2, 3}
```

Not: `a.remove(x)` inside `for (x in a)` — fails at run time with `FLET2504: A collection cannot be modified while it is being iterated.`

Keywords: difference, subtract, minus, removeAll, except, set difference, -, without
