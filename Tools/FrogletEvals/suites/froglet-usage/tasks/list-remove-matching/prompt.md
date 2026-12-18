# Remove every element that matches a condition

`retain(p)` keeps, in place, the elements the predicate accepts (the opposite of Kotlin's `removeIf`); removing inside a `for` over the same list stops the program.

Output:
```text
[8, 9, 4]
```

Not: `for (s in scores) { if (s < 4) { scores.removeAt(scores.indexOf(s)) } }` — fails at run time with `FLET2504: A collection cannot be modified while it is being iterated.`

Keywords: removeIf, removeAll, retainAll, retain, filter in place, delete matching, remove while iterating
