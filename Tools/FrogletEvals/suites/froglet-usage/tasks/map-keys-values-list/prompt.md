# Get the keys and the values of a map as lists

A map has no `keys` or `values` member (`FLET1213: Undefined native property 'keys'.`): `map.map((key, value) -> ...)` gives a list, key first, value second.

Output:
```text
[pear, apple] [3, 5] 8
```

Not: `votes.map((count, fruit) -> count)` (value first, as in JavaScript's `forEach`) — prints `[3, 5] [pear, apple]` instead.

Keywords: keys, values, keySet, keys(), values(), Object.keys, Object.values, list of keys, entries
