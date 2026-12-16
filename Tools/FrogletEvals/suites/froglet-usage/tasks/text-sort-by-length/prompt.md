# Sort strings by length

`sort` takes a comparator `(a, b) -> Int`: negative when `a` goes first. The sort is stable, so words of equal length keep their order.

Output:
```text
[fig, kiwi, pear, banana]
```

Not: `(a, b) -> b.length - a.length` — prints `[banana, kiwi, pear, fig]` where the example prints `[fig, kiwi, pear, banana]`.

Keywords: sortBy, sortedBy, comparator, sort by length, key=len, Comparator.comparing, stable sort
