# Sort a list in descending order

`sort(compare)` takes a function of two elements that answers an Int: negative when the first goes first. `(a, b) -> b - a` sorts from largest to smallest.

Output:
```text
[42, 19, 7]
```

Not: `scores.sort((a, b) -> a < b)` — fails at run time with `FLET3002: A sort comparator returns an Int, but this one returned 'Bool'.`

Keywords: descending, reverse order, sortDescending, comparator, sort(compare), largest first, reverse=True
