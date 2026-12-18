# Copy a list of lists so the inner lists are not shared

`xs[:]` and `clone()` are shallow: the inner lists stay shared. `deepClone()` copies them too.

Output:
```text
[[1, 2], [3, 4]] [[99, 2], [3, 4]]
```

Not: `grid.clone()` (or `grid[:]`) — prints `[[99, 2], [3, 4]] [[99, 2], [3, 4]]` instead.

Keywords: deep copy, deepClone, deepcopy, nested copy, clone, shallow copy, copy.deepcopy, structuredClone
