# Loop over a list that may be null

`for (x in list?)` runs zero times when the list is null and otherwise iterates it; `for (x in list)` is refused (`FLET1219`), and so is `?.forEach` (`FLET1213`).

Output:
```text
none yet
3
4
```

Not: `var safe = scores ?? empty` taken once, before `scores` changes — prints `none yet` instead.

Keywords: nullable list, optional iteration, orEmpty, ?.forEach, null collection, for in null, skip null
