# Remove a key and use its value

`remove(key)` answers whether the key was there (a Bool), not the removed value: read the value with `get` first.

Output:
```text
4 {apples: 12}
false
```

Not: `var pears = stock.remove("pears")` — prints `true {apples: 12}` / `false` instead.

Keywords: remove, delete, pop, del, remove key, Map.remove, discard, take
