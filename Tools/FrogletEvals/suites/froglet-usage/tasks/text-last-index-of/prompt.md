# Find the last occurrence of a substring

There is no `lastIndexOf`: it is refused with `FLET1213: Undefined native method 'lastIndexOf'.` Keep searching forward with `indexOf` on the rest until it fails.

Output:
```text
3 -1
```

Not: `text.indexOf(part)` — prints `1 -1` where the example prints `3 -1`.

Keywords: lastIndexOf, rfind, last occurrence, search from end, rindex, lastIndex, find last
