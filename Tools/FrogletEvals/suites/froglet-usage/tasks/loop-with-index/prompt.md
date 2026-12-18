# Loop over a list with the index of each element

`for (i, name in names.enumerate())` gives the index and the element; `for (i, name in names)` is refused (`FLET1473`). `indexOf` gives the first position of a value, wrong for duplicates.

Output:
```text
0 Ada
1 Kat
2 Ada
```

Not: `names.indexOf(name)` as the index — prints `0 Ada` / `1 Kat` / `0 Ada` instead.

Keywords: enumerate, withIndex, forEachIndexed, index and value, for i, entries, indices
