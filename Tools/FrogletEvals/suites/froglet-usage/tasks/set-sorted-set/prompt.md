# Keep values sorted and find the nearest one

`SortedSet<T>` iterates in ascending order and answers `floor(x)` (the greatest value not above x) and `ceiling(x)`, both null when there is none.

Output:
```text
SortedSet{10, 30, 50, 90} 10 90
30 50 -1
```

Not: `Set<Int>` for sorted values — prints `Set{50, 10, 90, 30} 10 90` instead.

Keywords: SortedSet, TreeSet, sorted set, floor, ceiling, nearest, bisect, ordered set, lower_bound
