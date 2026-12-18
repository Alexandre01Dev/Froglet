# Take part of a list (slice)

`list[start:end:step]` works as in Python: the start is included, the end excluded, each bound optional, and the result is a new list. Note that `String.substring(start, length)` takes a length, a slice an end.

Output:
```text
[1, 2, 3]
[0, 1] [4, 5]
[0, 2, 4]
```

Not: `xs[1:3]` for the three elements from index 1 — prints `[1, 2]` / `[0, 1] [4, 5]` / `[0, 2, 4]` instead.

Keywords: slice, subList, sublist, range of list, xs[a:b], take part, splice, copyOfRange
