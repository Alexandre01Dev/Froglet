# Keep the entries of a map that match a condition

`filter((key, value) -> ...)` on a map returns a new map and leaves the source alone; removing entries inside a `for` over the map stops the program.

Output:
```text
{tea: 3, cake: 5} {tea: 3, cake: 5, pie: 8}
```

Not: `prices.remove(item)` inside `for (item, price in prices)` — fails at run time with `FLET2504: A collection cannot be modified while it is being iterated.`

Keywords: filter map, filterValues, filterKeys, dict comprehension, remove entries, where, removeIf
