# Transform every element into a new list (map)

`map(f)` returns a new list and leaves the source alone; `replaceAll(f)` changes the list itself, so through a shared reference the original changes too.

Output:
```text
[8, 20] [4, 10]
```

Not: `var doubled = prices` then `doubled.replaceAll(p -> p * 2)` — prints `[8, 20] [8, 20]` instead.

Keywords: map, transform, Select, list comprehension, convert each, map(), apply, collect
