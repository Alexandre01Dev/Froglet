# Iterate over a map in key order

A map iterates in insertion order, not sorted: sort a list of its keys first (or use a `SortedMap`).

Output:
```text
apple 5
fig 1
pear 3
```

Not: `for (fruit, count in votes)` expecting key order — prints `pear 3` / `apple 5` / `fig 1` instead.

Keywords: sorted keys, order, toSortedMap, sorted(dict), TreeMap, iteration order, insertion order, sort keys
