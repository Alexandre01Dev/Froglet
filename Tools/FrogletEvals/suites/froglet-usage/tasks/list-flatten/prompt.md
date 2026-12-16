# Flatten a list of lists

`flatMap(row -> row)` joins the inner lists into one list; `map` keeps them nested.

Output:
```text
[1, 2, 3, 4, 5]
```

Not: `nested.map(row -> row)` — prints `[[1, 2], [3], [4, 5]]` instead.

Keywords: flatten, flatMap, flat, concat all, chain, itertools.chain, SelectMany, nested list
