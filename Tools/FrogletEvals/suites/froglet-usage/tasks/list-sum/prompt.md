# Sum the numbers of a list

`sum()` ends a chain and gives 0 for an empty list; there is no global `sum` (`FLET1204: Undefined function 'sum'.`). In an index loop, `0..xs.length - 1` stops one short, because `..` excludes its end.

Output:
```text
20
0
```

Not: `for (i in 0..prices.length - 1) { total += prices[i] }` — prints `14` / `0` instead.

Keywords: sum, total, add up, reduce, fold, sumOf, sum(), accumulate
