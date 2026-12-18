# Loop over a list that grows during the loop (work list)

A `for` refuses a list that changes under it, where Python would keep going: walk a growing work list with a `while` and an index.

Output:
```text
[1, 2, 4, 8]
```

Not: `todo.add(...)` inside `for (n in todo)` — fails at run time with `FLET2504: A collection cannot be modified while it is being iterated.`

Keywords: work list, queue, BFS, append while iterating, growing list, worklist, frontier, while loop
