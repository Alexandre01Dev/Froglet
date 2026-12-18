# Invert a map (swap keys and values)

Several keys can share a value: decide which one wins. Here the first key seen is kept, by testing `containsKey` before writing.

Output:
```text
{30: kat, 25: mo}
```

Not: `nameByAge[age] = name` for every entry — prints `{30: ada, 25: mo}` instead.

Keywords: invert, reverse map, swap keys values, inverse, flip dict, associateBy, bidirectional
