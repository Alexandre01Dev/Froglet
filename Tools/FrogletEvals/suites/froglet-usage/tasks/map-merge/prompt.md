# Merge two maps, the second one winning

Maps have no `+` or `putAll`: copy the first with `clone()` and set the second's entries into the copy. Assigning the map shares it, so the first map would change.

Output:
```text
{x: 1, y: 20, z: 30} {x: 1, y: 2}
```

Not: `var merged = a` — prints `{x: 1, y: 20, z: 30} {x: 1, y: 20, z: 30}` instead.

Keywords: merge, putAll, update, plus, spread, Object.assign, {**a, **b}, combine maps, union
