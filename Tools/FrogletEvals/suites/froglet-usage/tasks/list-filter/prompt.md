# Keep the elements that match a condition (filter)

`filter(p)` makes a new list of the elements the predicate accepts, wherever they are; `takeWhile(p)` stops at the first element it rejects.

Output:
```text
[8, 9] [3, 8, 1, 9]
```

Not: `scores.takeWhile(s -> s > 5)` — prints `[] [3, 8, 1, 9]` instead.

Keywords: filter, where, select, keep, grep, list comprehension, Where(), filter(), predicate
